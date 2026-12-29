using Kavita.Models.DTOs.Goodreads;
using Xunit.Abstractions;
using static Kavita.Models.DTOs.Goodreads.GoodreadsChangeKind;

namespace Kavita.Services.Tests.Goodreads;

/// <summary>
/// Want to Read, and what is left to do on Goodreads
/// </summary>
public sealed class GoodreadsShelfTests(ITestOutputHelper outputHelper) : GoodreadsSyncTest(outputHelper)
{
    [Fact]
    public async Task TheFirstSync_AddsTheShelf_AndListsTheRest()
    {
        await SetupLibrary();
        await AddInKavita("Nexus");
        Shelves.AddRange([new Shelved("Vicious"), new Shelved("Somewhere Else"), new Shelved("Leviathan Wakes", "read")]);
        await TurnOn(wantToRead: true);

        await Sync();

        Assert.Equal(["Nexus", "Vicious"], await ListInKavita());
        Assert.Equal([(101, WantToRead, "Nexus")], await Changes());
        Assert.Equal((GoodreadsShelvesResult.Success, 2, 1, 1, 0), await Status());
    }

    [Fact]
    public async Task OnlyLooksUpBooksThatMatter()
    {
        await SetupLibrary();
        await AddInKavita("Nexus");
        await ReadInKavita("Vicious", 5);
        await TurnOn(wantToRead: true, progress: true);

        await Sync();

        var status = await GetStatus();
        Assert.Equal((2, 2, 2), (status.BookCount, status.CheckedCount, status.FoundCount));
        Assert.Empty(await SeriesRatings());
        Assert.Equal(string.Empty, await SeriesLinks("Nexus"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("read")]
    [InlineData("currently-reading")]
    public async Task ABookThatLeavesTheShelf_LeavesKavitaToo(string? newShelf)
    {
        await SetupLibrary();
        Shelves.AddRange([new Shelved("Vicious"), new Shelved("Nexus")]);
        await TurnOn(wantToRead: true);
        await Sync();

        Shelves.RemoveAt(0);
        if (newShelf != null) Shelves.Add(new Shelved("Vicious", newShelf));
        await Sync();

        Assert.Equal(["Nexus"], await ListInKavita());
        Assert.Empty(await Changes());
        Assert.Equal((GoodreadsShelvesResult.Success, 1, 1, 0, 1), await Status());
    }

    [Fact]
    public async Task ASeriesTheUserRemoves_IsListed_UntilItIsOffTheShelf()
    {
        await SetupLibrary();
        Shelves.AddRange([new Shelved("Vicious"), new Shelved("Nexus")]);
        await TurnOn(wantToRead: true);
        await Sync();

        await RemoveInKavita("Vicious");
        Assert.Equal([(100, Remove, "Vicious")], await Changes());
        await Sync();
        Assert.Equal(["Nexus"], await ListInKavita());
        Assert.Equal([(100, Remove, "Vicious")], await Changes());

        Shelves.RemoveAt(0);
        await Sync();
        Assert.Equal(["Nexus"], await ListInKavita());
        Assert.Empty(await Changes());
    }

    [Fact]
    public async Task ReadingInKavita_IsListed_UntilTheShelvesShowIt()
    {
        await SetupLibrary();
        Shelves.AddRange([new Shelved("Vicious"), new Shelved("Nexus", "currently-reading")]);
        await ReadInKavita("Vicious", 5);
        await FinishInKavita("Nexus");
        await FinishInKavita("Leviathan Wakes");
        await TurnOn(wantToRead: true, progress: true);

        await Sync();

        Assert.Equal([(100, CurrentlyReading, "Vicious"), (101, Read, "Nexus"), (102, Read, "Leviathan Wakes")], await Changes());
        var changes = (await CreateService().GetChanges()).Changes;
        Assert.Equal([null, DateOnly.FromDateTime(Finished), DateOnly.FromDateTime(Finished)], changes.OrderBy(c => c.BookId).Select(c => c.FinishedOn));
        Assert.All(changes, c => Assert.Equal($"https://www.goodreads.com/book/show/{c.BookId}", c.Url));

        Shelves.Clear();
        Shelves.AddRange([new Shelved("Vicious", "currently-reading"), new Shelved("Nexus", "read"), new Shelved("Leviathan Wakes", "read")]);
        await Sync();

        Assert.Empty(await Changes());
    }

    [Fact]
    public async Task LeavesOutWhatWasOnlyOpened_OrIsNotOnGoodreads()
    {
        await SetupLibrary();
        await FinishInKavita("A Magazine");
        await ReadInKavita("Vicious", 0);
        await TurnOn(progress: true);

        await Sync();

        Assert.Empty(await Changes());
    }

    [Fact]
    public async Task ReadingAgain_DoesNotUndoARead()
    {
        await SetupLibrary();
        Shelves.Add(new Shelved("Vicious", "read", BookId: 555));
        await ReadInKavita("Vicious", 5);
        await TurnOn(progress: true);

        await Sync();

        Assert.Empty(await Changes());
    }

    [Fact]
    public async Task ChangesTheShelvedEdition()
    {
        await SetupLibrary();
        Shelves.Add(new Shelved("Vicious", BookId: 555));
        await FinishInKavita("Vicious");
        await TurnOn(progress: true);

        await Sync();

        Assert.Equal([(555, Read, "Vicious")], await Changes());
        // Importing the edition from the library would add the book a second time
        Assert.Equal(1, (await CreateService().GetImportFile()).Count(c => c == '\n'));
    }

    [Fact]
    public async Task ImportFile_HasIsbnsFromThePages()
    {
        await SetupLibrary();
        await AddInKavita("Nexus");
        await FinishInKavita("Vicious");
        await TurnOn(wantToRead: true, progress: true);

        await Sync();

        var lines = (await CreateService().GetImportFile()).Split("\r\n");
        Assert.StartsWith("Vicious,V. E. Schwab,,9780765335340,2026/11/20,", lines[1]);
        Assert.EndsWith(",read,read", lines[1]);
        Assert.StartsWith("Nexus,Yuval Noah Harari,,9780593734223,,", lines[2]);
        Assert.EndsWith(",to-read,to-read", lines[2]);
        Goodreads.ShouldHaveCalled("*/book/show/*").Times(2);
    }

    [Fact]
    public async Task HidesIgnoredChanges()
    {
        await SetupLibrary();
        await FinishInKavita("Vicious");
        await FinishInKavita("Nexus");
        await TurnOn(progress: true);
        await Sync();

        var changes = await CreateService().Ignore(new IgnoreGoodreadsChangeDto(100, Read));

        Assert.Equal(("Nexus", 1), (changes.Changes.Single().Title, changes.IgnoredCount));
        await Sync();
        Assert.Equal([(101, Read, "Nexus")], await Changes());
        Assert.DoesNotContain("Vicious", await CreateService().GetImportFile());

        changes = await CreateService().StopIgnoring();
        Assert.Equal((2, 0), (changes.Changes.Count, changes.IgnoredCount));
    }

    [Fact]
    public async Task ChangesNothing_WhenTheShelvesCannotBeRead()
    {
        await SetupLibrary();
        Shelves.Add(new Shelved("Vicious"));
        await TurnOn(wantToRead: true);
        await Sync();

        IsDown = true;
        await Sync();

        Assert.Equal(["Vicious"], await ListInKavita());
        Assert.Equal(GoodreadsShelvesResult.Failed, (await Status()).Result);
    }

    [Fact]
    public async Task ChangesNothing_WhenAllShelvesAreSuddenlyEmpty()
    {
        await SetupLibrary();
        Shelves.Add(new Shelved("Vicious"));
        await TurnOn(wantToRead: true);
        await Sync();

        Shelves.Clear();
        await Sync();

        Assert.Equal(["Vicious"], await ListInKavita());
        Assert.Equal(GoodreadsShelvesResult.Empty, (await Status()).Result);
    }

    [Fact]
    public async Task StartsOver_WithAnotherProfile()
    {
        await SetupLibrary();
        Shelves.Add(new Shelved("Vicious"));
        await TurnOn(wantToRead: true);
        await Sync();

        Shelves[0] = new Shelved("Nexus");
        await TurnOn(wantToRead: true, profile: 5);
        Assert.Empty(await Changes());
        await Sync();

        Assert.Equal(["Nexus", "Vicious"], await ListInKavita());
        Assert.Equal([(100, WantToRead, "Vicious")], await Changes());
    }

    [Fact]
    public async Task ForgetsWhatWasShared_WhenTurnedOff()
    {
        await SetupLibrary();
        Shelves.Add(new Shelved("Vicious"));
        await TurnOn(wantToRead: true);
        await Sync();
        await TurnOn();
        await Sync();
        Assert.Empty(await Changes());

        await RemoveInKavita("Vicious");
        await TurnOn(wantToRead: true);
        await Sync();

        Assert.Equal(["Vicious"], await ListInKavita());
    }

    [Fact]
    public async Task DoesNothing_WithoutAProfile()
    {
        await SetupLibrary();
        await AddInKavita("Vicious");
        await TurnOn(wantToRead: true, progress: true, profile: 0);

        await Sync();

        Goodreads.ShouldNotHaveMadeACall();
        Assert.Empty(await Changes());
        Assert.False(FileSystem.File.Exists(StateFile) && (await GetStatus()).LastRunUtc != null);
    }

    private async Task<List<(int, GoodreadsChangeKind, string)>> Changes()
    {
        return (await CreateService().GetChanges()).Changes.Select(c => (c.BookId, c.Kind, c.Title)).OrderBy(c => c.BookId).ToList();
    }

    private async Task<(GoodreadsShelvesResult Result, int Shelf, int Matched, int Added, int Removed)> Status()
    {
        var shelves = (await GetStatus()).Shelves!;
        return (shelves.Result, shelves.ShelfCount, shelves.MatchCount, shelves.AddedToKavita, shelves.RemovedFromKavita);
    }
}
