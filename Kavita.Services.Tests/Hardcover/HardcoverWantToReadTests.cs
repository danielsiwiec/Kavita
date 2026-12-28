using System.Text.Json;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Models.Entities.Progress;
using Kavita.Models.Entities.User;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.Hardcover;

public sealed class HardcoverWantToReadTests(ITestOutputHelper outputHelper) : HardcoverSyncTest(outputHelper)
{
    private const int WantToRead = 1;
    private const int Reading = 2;
    private const int Read = 3;

    private sealed record Tracked(string Title, int Status = WantToRead, double? Rating = null, bool HasReview = false, string? Notes = null, int? BookId = null);

    private static readonly (string Title, string Author)[] Catalog =
    [
        ("Vicious", "V. E. Schwab"), ("The Institute", "Stephen King"), ("Nexus", "Yuval Noah Harari"), ("Leviathan Wakes", "James S. A. Corey"),
        ("Caliban's War", "James S. A. Corey"), ("Hidden Book", "Hidden Author"), ("Somewhere Else", "Nobody")
    ];

    /// <summary>
    /// What the user keeps track of on Hardcover. The sync changes it like the real one
    /// </summary>
    private List<Tracked> _hardcover = [];
    private int _hardcoverUserId = 1;

    [Fact]
    public async Task TheFirstSync_AddsWhatEitherSideMisses()
    {
        await SetupLibrary();
        await AddInKavita("The Institute");
        _hardcover = [new Tracked("Vicious"), new Tracked("Somewhere Else"), new Tracked("Nexus", Read)];

        await Sync();

        Assert.Equal(["The Institute", "Vicious"], await ListInKavita());
        Assert.Equal(["Somewhere Else", "The Institute", "Vicious"], Shelf());
        Assert.Equal((HardcoverWantToReadResult.Success, 2, 1, 1, 0, 1, 0), await Status());
    }

    [Fact]
    public async Task ChangesNothing_WhenBothSidesAreTheSame()
    {
        await SetupLibrary();
        await AddInKavita("Vicious");
        _hardcover = [new Tracked("Vicious")];

        await Sync();
        await Sync();

        Assert.Equal(["Vicious"], await ListInKavita());
        Assert.Equal(["Vicious"], Shelf());
        Assert.Equal((HardcoverWantToReadResult.Success, 1, 1, 0, 0, 0, 0), await Status());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Reading)]
    [InlineData(Read)]
    public async Task RemovesASeriesInKavita_WhenItsBookLeavesTheShelf(int? newStatus)
    {
        await SetupLibrary();
        await AddInKavita("The Institute");
        _hardcover = [new Tracked("Vicious")];
        await Sync();

        _hardcover = newStatus == null ? [] : [new Tracked("Vicious", newStatus.Value), new Tracked("The Institute", newStatus.Value)];
        _hardcover.Add(new Tracked("Somewhere Else"));
        await Sync();

        Assert.Empty(await ListInKavita());
        Assert.Equal(["Somewhere Else"], Shelf());
        Assert.Equal((HardcoverWantToReadResult.Success, 1, 0, 0, 2, 0, 0), await Status());
    }

    [Fact]
    public async Task RemovesABookOnHardcover_WhenItsSeriesIsRemovedInKavita()
    {
        await SetupLibrary();
        await AddInKavita("The Institute");
        _hardcover = [new Tracked("Vicious"), new Tracked("Nexus")];
        await Sync();

        await RemoveInKavita("Vicious", "The Institute");
        await Sync();

        Assert.Equal(["Nexus"], await ListInKavita());
        Assert.Equal(["Nexus"], Shelf());
        Assert.Equal((HardcoverWantToReadResult.Success, 3, 3, 0, 0, 0, 2), await Status());
    }

    [Fact]
    public async Task SyncsASeriesAgain_WhenEitherSideAddsItAgain()
    {
        await SetupLibrary();
        _hardcover = [new Tracked("Vicious"), new Tracked("Nexus")];
        await Sync();
        await RemoveInKavita("Vicious", "Nexus");
        await Sync();
        Assert.Empty(Shelf());

        await AddInKavita("Vicious");
        _hardcover = [new Tracked("Nexus")];
        await Sync();

        Assert.Equal(["Nexus", "Vicious"], await ListInKavita());
        Assert.Equal(["Nexus", "Vicious"], Shelf());
    }

    public static readonly TheoryData<double?, bool, string?> Details = new() { { 4.5, false, null }, { null, true, null }, { null, false, "From Anna" } };

    [Theory]
    [MemberData(nameof(Details))]
    public async Task KeepsABookOnHardcover_WhenTheUserAddedSomethingToIt(double? rating, bool hasReview, string? notes)
    {
        await SetupLibrary();
        _hardcover = [new Tracked("Vicious", Rating: rating, HasReview: hasReview, Notes: notes)];
        await Sync();

        await RemoveInKavita("Vicious");
        await Sync();
        await Sync();

        Assert.Equal(["Vicious"], Shelf());
        Assert.Empty(await ListInKavita());
    }

    [Theory]
    [InlineData(Reading)]
    [InlineData(Read)]
    public async Task LeavesBooksAlone_WhichTheUserReadsOnHardcover(int status)
    {
        await SetupLibrary();
        await AddInKavita("Vicious");
        _hardcover = [new Tracked("Vicious", status)];

        await Sync();
        await Sync();

        Assert.Equal([new Tracked("Vicious", status)], _hardcover);
        Assert.Equal(["Vicious"], await ListInKavita());
    }

    [Fact]
    public async Task DoesNotShelveADuplicate_OfABookTheUserHasRead()
    {
        await SetupLibrary();
        await AddInKavita("Vicious");
        _hardcover = [new Tracked("Vicious", Read, BookId: 999)];

        await Sync();

        Assert.Empty(Shelf());
        Assert.Equal(["Vicious"], await ListInKavita());
    }

    [Fact]
    public async Task ShelvesTheNextBookOfASeries()
    {
        await SetupLibrary();
        await AddInKavita("The Expanse");
        await Finish("Leviathan Wakes");

        await Sync();

        Assert.Equal(["Caliban's War"], Shelf());
        Assert.Equal(["The Expanse"], await ListInKavita());
    }

    [Fact]
    public async Task ASeriesStays_WhileOneOfItsBooksIsShelved()
    {
        await SetupLibrary();
        _hardcover = [new Tracked("Leviathan Wakes"), new Tracked("Caliban's War")];
        await Sync();
        Assert.Equal(["The Expanse"], await ListInKavita());

        _hardcover = [new Tracked("Caliban's War")];
        await Sync();
        Assert.Equal(["The Expanse"], await ListInKavita());
        Assert.Equal(["Caliban's War"], Shelf());

        await RemoveInKavita("The Expanse");
        await Sync();
        Assert.Empty(Shelf());
    }

    [Fact]
    public async Task SkipsFinishedBooks()
    {
        await SetupLibrary();
        await Finish("Vicious");
        _hardcover = [new Tracked("Vicious")];

        await Sync();

        Assert.Empty(await ListInKavita());
        Assert.Equal(["Vicious"], Shelf());
    }

    /// <summary>
    /// Kavita does that by itself, so it says nothing about the shelf
    /// </summary>
    [Fact]
    public async Task KeepsABookOnHardcover_WhenKavitaRemovesTheFinishedSeries()
    {
        await SetupLibrary();
        _hardcover = [new Tracked("Vicious")];
        await Sync();

        await Finish("Vicious");
        await RemoveInKavita("Vicious");
        await Sync();
        await Sync();

        Assert.Equal(["Vicious"], Shelf());
        Assert.Empty(await ListInKavita());
    }

    [Fact]
    public async Task KeepsABookOnHardcover_WhenItsSeriesLeavesTheLibrary()
    {
        await SetupLibrary();
        _hardcover = [new Tracked("Vicious"), new Tracked("Nexus")];
        await Sync();

        Context.ChangeTracker.Clear();
        await Context.Series.Where(s => s.Name == "Vicious").ExecuteDeleteAsync();
        await Sync();

        Assert.Equal(["Nexus", "Vicious"], Shelf());
        Assert.Equal(["Nexus"], await ListInKavita());
    }

    [Fact]
    public async Task ChangesNothing_WhenHardcoverShowsNoBooksAtAll()
    {
        await SetupLibrary();
        _hardcover = [new Tracked("Vicious")];
        await Sync();

        _hardcover = [];
        await AddInKavita("Nexus");
        await Sync();

        Assert.Equal(["Nexus", "Vicious"], await ListInKavita());
        Assert.Empty(_hardcover);
        Assert.Equal(HardcoverWantToReadResult.EmptyLibrary, (await Status()).Result);
    }

    [Theory]
    [InlineData("Bad Gateway", 502, HardcoverWantToReadResult.Failed)]
    [InlineData("""{"error":"insufficient_scope","scope":"read:library"}""", 403, HardcoverWantToReadResult.MissingPermission)]
    public async Task ChangesNothing_WhenTheShelfCannotBeRead(string body, int status, HardcoverWantToReadResult result)
    {
        await SetupLibrary();
        _hardcover = [new Tracked("Vicious")];
        await Sync();

        await AddInKavita("Nexus");
        await RemoveInKavita("Vicious");
        await Sync(failingQuery: "user_books(", body, status);
        Assert.Equal(["Nexus"], await ListInKavita());
        Assert.Equal(["Vicious"], Shelf());
        Assert.Equal(result, (await Status()).Result);

        await Sync();
        Assert.Equal(["Nexus"], Shelf());
        Assert.Equal(["Nexus"], await ListInKavita());
    }

    [Theory]
    [InlineData("""{"error":"insufficient_scope","scope":"write:library"}""", 403, HardcoverWantToReadResult.MissingPermission)]
    [InlineData("""{"data":{"insert_user_book":{"id":null,"error":"Book not found"}}}""", 200, HardcoverWantToReadResult.Failed)]
    public async Task TriesAgain_WhenTheShelfCannotBeChanged(string body, int status, HardcoverWantToReadResult result)
    {
        await SetupLibrary();
        await AddInKavita("Nexus");
        _hardcover = [new Tracked("Vicious")];

        await Sync(failingQuery: "insert_user_book(", body, status);
        Assert.Equal(["Nexus", "Vicious"], await ListInKavita());
        Assert.Equal(["Vicious"], Shelf());
        Assert.Equal(result, (await Status()).Result);

        await Sync();
        Assert.Equal(["Nexus", "Vicious"], Shelf());
        Assert.Equal(["Nexus", "Vicious"], await ListInKavita());
    }

    [Fact]
    public async Task OnlyAdds_AfterItWasTurnedOff()
    {
        await SetupLibrary();
        _hardcover = [new Tracked("Vicious"), new Tracked("Nexus")];
        await Sync();

        await TurnOn(ratings: true);
        await RemoveInKavita("Vicious");
        await Sync();
        Assert.Equal(["Nexus", "Vicious"], Shelf());
        Assert.Equal(["Nexus"], await ListInKavita());

        await TurnOn(wantToRead: true);
        _hardcover = [new Tracked("Vicious")];
        await Sync();
        Assert.Equal(["Nexus", "Vicious"], Shelf());
        Assert.Equal(["Nexus", "Vicious"], await ListInKavita());
    }

    [Fact]
    public async Task OnlyAdds_WhenTheKeyBelongsToSomeoneElse()
    {
        await SetupLibrary();
        _hardcover = [new Tracked("Vicious")];
        await Sync();

        _hardcoverUserId = 2;
        _hardcover = [new Tracked("Nexus")];
        await Sync();

        Assert.Equal(["Nexus", "Vicious"], await ListInKavita());
        Assert.Equal(["Nexus", "Vicious"], Shelf());
    }

    [Fact]
    public async Task FindsADuplicateOnHardcoverByItsTitle()
    {
        await SetupLibrary();
        await AddInKavita("Vicious");
        _hardcover = [new Tracked("Vicious", BookId: 77)];
        await Sync();
        Assert.Single(_hardcover);

        await RemoveInKavita("Vicious");
        await Sync();
        Assert.Empty(_hardcover);
    }

    [Fact]
    public async Task KeepsASeries_WhenItsShelvedBookIsNoLongerFound()
    {
        await SetupLibrary();
        _hardcover = [new Tracked("Vicious")];
        await Sync();

        await Context.Chapter.Where(c => c.TitleName == "Vicious").ExecuteUpdateAsync(s => s.SetProperty(c => c.TitleName, "Nikczemni"));
        await Sync();

        Assert.Equal(["Vicious"], await ListInKavita());
        Assert.Equal(["Vicious"], Shelf());
    }

    [Fact]
    public async Task IgnoresOtherLibraries()
    {
        await SetupLibrary();
        await AddInKavita("A Comic");
        _hardcover = [new Tracked("Hidden Book")];

        await Sync();
        await Sync();

        Assert.Equal(["A Comic"], await ListInKavita());
        Assert.Equal(["Hidden Book"], Shelf());
    }

    [Fact]
    public async Task ReadsTheWholeShelf()
    {
        await SetupLibrary();
        RestartHardcover();
        Respond("user_books(", new { me = new[] { new { id = 1, user_books = new[] { Entry(3, new Tracked("Vicious")) } } } }, "\"after\":0,");
        Respond("user_books(", new { me = new[] { new { id = 1, user_books = new[] { Entry(8, new Tracked("Nexus")) } } } }, "\"after\":3,");
        Respond("user_books(", new { me = new[] { new { id = 1, user_books = Array.Empty<object>() } } }, "\"after\":8,");

        await CreateService().Sync();

        Assert.Equal(["Nexus", "Vicious"], await ListInKavita());
    }

    private async Task SetupLibrary()
    {
        await SetupLibrary("good-key",
            CreateSeries("Vicious", new LibraryBook("Vicious", "V. E. Schwab")),
            CreateSeries("The Institute", new LibraryBook("The Institute", "Stephen King")),
            CreateSeries("Nexus", new LibraryBook("Nexus", "Yuval Noah Harari")),
            CreateSeries("The Expanse", new LibraryBook("Leviathan Wakes", "James S. A. Corey"), new LibraryBook("Caliban's War", "James S. A. Corey")));
        await TurnOn(wantToRead: true);
    }

    private static int BookId(string title) => Array.FindIndex(Catalog, b => b.Title == title) + 100;

    private static object Entry(int id, Tracked entry)
    {
        return new
        {
            id, book_id = entry.BookId ?? BookId(entry.Title), status_id = entry.Status, rating = entry.Rating, has_review = entry.HasReview, private_notes = entry.Notes, owned = false,
            book = new { title = entry.Title, cached_contributors = new object[] { new { contribution = "Translator", author = new { name = "Someone" } }, new { contribution = (string?) null, author = new { name = Catalog.First(b => b.Title == entry.Title).Author } } } }
        };
    }

    /// <summary>
    /// Entry Ids are positions in <see cref="_hardcover"/>, starting with 1
    /// </summary>
    private async Task Sync(string? failingQuery = null, string body = "", int status = 200)
    {
        RestartHardcover();
        if (failingQuery != null) Hardcover.ForCallsTo("*").WithRequestBody($"*{failingQuery}*").RespondWith(body, status);
        foreach (var (title, author) in Catalog)
        {
            RespondWithSearch(title, SearchResult(title, author, BookId(title), genres: "Fiction"));
        }
        Respond("user_books(", new { me = new[] { new { id = _hardcoverUserId, user_books = _hardcover.Select((entry, i) => Entry(i + 1, entry)) } } }, "\"after\":0,");
        Respond("user_books(", new { me = new[] { new { id = _hardcoverUserId, user_books = Array.Empty<object>() } } });
        Respond("insert_user_book(", new { insert_user_book = new { id = 1, error = (string?) null } });
        Respond("delete_user_book(", new { delete_user_book = new { id = 1 } });

        await CreateService().Sync();

        ApplyChanges(failingQuery);
    }

    private void ApplyChanges(string? failingQuery)
    {
        var calls = Hardcover.CallLog
            .Where(c => failingQuery == null || !c.RequestBody.Contains(failingQuery))
            .Select(c => JsonDocument.Parse(c.RequestBody).RootElement)
            .ToList();

        var removed = calls.Where(c => IsCall(c, "delete_user_book(")).Select(c => _hardcover[c.GetProperty("variables").GetProperty("id").GetInt32() - 1]).ToList();
        _hardcover = _hardcover.Except(removed).ToList();
        _hardcover.AddRange(calls.Where(c => IsCall(c, "insert_user_book(")).Select(c => new Tracked(
            Catalog[c.GetProperty("variables").GetProperty("bookId").GetInt32() - 100].Title, c.GetProperty("variables").GetProperty("status").GetInt32())));
        return;

        static bool IsCall(JsonElement call, string query) => call.GetProperty("query").GetString()!.Contains(query);
    }

    private List<string> Shelf() => _hardcover.Where(b => b.Status == WantToRead).Select(b => b.Title).Order().ToList();

    private async Task<(HardcoverWantToReadResult Result, int Shelf, int Matched, int AddedToKavita, int RemovedFromKavita, int AddedToHardcover, int RemovedFromHardcover)> Status()
    {
        var status = (await GetStatus()).WantToRead!;
        return (status.Result, status.ShelfCount, status.MatchCount, status.AddedToKavita, status.RemovedFromKavita, status.AddedToHardcover, status.RemovedFromHardcover);
    }

    private Task<List<string>> ListInKavita()
    {
        return Context.AppUser.Where(u => u.Id == UserId).SelectMany(u => u.WantToRead).Select(w => w.Series.Name).OrderBy(n => n).ToListAsync();
    }

    private async Task AddInKavita(string seriesName)
    {
        Context.ChangeTracker.Clear();
        var seriesId = await SeriesId(seriesName);
        var user = await Context.AppUser.Include(u => u.WantToRead).SingleAsync(u => u.Id == UserId);
        user.WantToRead.Add(new AppUserWantToRead { SeriesId = seriesId });
        await Context.SaveChangesAsync();
    }

    private async Task RemoveInKavita(params string[] seriesNames)
    {
        Context.ChangeTracker.Clear();
        var user = await Context.AppUser.Include(u => u.WantToRead).ThenInclude(w => w.Series).SingleAsync(u => u.Id == UserId);
        user.WantToRead = user.WantToRead.Where(w => !seriesNames.Contains(w.Series.Name)).ToList();
        await Context.SaveChangesAsync();
    }

    private async Task Finish(string title)
    {
        Context.ChangeTracker.Clear();
        var chapter = await Context.Chapter.Include(c => c.Volume).ThenInclude(v => v.Series).SingleAsync(c => c.TitleName == title);
        Context.AppUserProgresses.Add(new AppUserProgress
        {
            AppUserId = UserId, ChapterId = chapter.Id, VolumeId = chapter.VolumeId, SeriesId = chapter.Volume.SeriesId,
            LibraryId = chapter.Volume.Series.LibraryId, PagesRead = chapter.Pages
        });
        await Context.SaveChangesAsync();
    }
}
