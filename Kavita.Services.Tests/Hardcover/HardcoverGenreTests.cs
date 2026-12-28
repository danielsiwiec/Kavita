using Kavita.Database.Repositories;
using Kavita.Models.Builders;
using Kavita.Models.DTOs.Dashboard;
using Kavita.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.Hardcover;

public sealed class HardcoverGenreTests(ITestOutputHelper outputHelper) : HardcoverSyncTest(outputHelper)
{
    [Fact]
    public async Task ReplacesTheGenresOfBooksAndSeries()
    {
        await SetupLibrary();
        RespondWithMappings(("1", "Vicious", "Dark Fantasy", 8), ("1", "Vicious", "Superheroes", 1), ("2", "Leviathan Wakes", "Space Opera", 5), ("3", "Caliban's War", "Horror", 5));

        await Sync();

        Assert.Equal("Dark Fantasy", await SeriesGenres("Vicious"));
        Assert.Equal("Dark Fantasy", await BookGenres("Vicious"));
        Assert.Equal("Horror, Space Opera", await SeriesGenres("The Expanse"));
        Assert.Equal("Space Opera", await BookGenres("Leviathan Wakes"));
        Assert.Equal((5, 5, 3, false), await Status());
    }

    [Fact]
    public async Task KeepsTheOriginalGenres_WhenHardcoverHasNone()
    {
        await SetupLibrary();
        RespondWithMappings(("1", "Vicious", "General", 8));

        await Sync();

        Assert.Equal("Original", await SeriesGenres("Vicious"));
        Assert.Equal("Original", await BookGenres("Hyperion"));
        Assert.Equal("Original", await SeriesGenres("A Comic"));
        Assert.Empty(await LockedSeries());
    }

    [Fact]
    public async Task LocksTheNewGenres_SoThatScansKeepThem()
    {
        await SetupLibrary();
        RespondWithMappings(("1", "Vicious", "Fantasy", 8));

        await Sync();

        Assert.Equal(["Vicious"], await LockedSeries());
        Assert.True(await Context.Chapter.Where(c => c.TitleName == "Vicious").Select(c => c.GenresLocked).SingleAsync());
    }

    [Fact]
    public async Task WritesGenresTheSameWayEverywhere()
    {
        await SetupLibrary();
        await SetSeriesGenres("Nexus", "self help", false);
        RespondWithMappings(("1", "Vicious", "Self-Help", 8));

        await Sync();
        Assert.Equal("Self-Help", await SeriesGenres("Vicious"));
        Assert.Equal("Self-Help", await SeriesGenres("Nexus"));
    }

    [Fact]
    public async Task KeepsGenresTheUserLocked()
    {
        await SetupLibrary();
        await SetSeriesGenres("Vicious", "Mine", true);
        RespondWithMappings(("1", "Vicious", "Fantasy", 8));

        await Sync();
        await TurnOff();

        Assert.Equal("Mine", await SeriesGenres("Vicious"));
        Assert.Equal(["Vicious"], await LockedSeries());
    }

    [Fact]
    public async Task PutsTheOriginalGenresBack_WhenItIsTurnedOff()
    {
        await SetupLibrary();
        RespondWithMappings(("1", "Vicious", "Fantasy", 8), ("2", "Leviathan Wakes", "Space Opera", 5));
        await Sync();
        await Sync();

        await TurnOff();

        Assert.Equal("Original", await SeriesGenres("Vicious"));
        Assert.Equal("Original", await BookGenres("Vicious"));
        Assert.Equal("Original", await SeriesGenres("The Expanse"));
        Assert.Empty(await LockedSeries());
        Assert.Equal(0, (await Status()).Replaced);
    }

    [Fact]
    public async Task KeepsWhatTheUserChangedSince()
    {
        await SetupLibrary();
        RespondWithMappings(("1", "Vicious", "Fantasy", 8));
        await Sync();
        await SetSeriesGenres("Vicious", "Mine", true);

        await Sync();
        Assert.Equal("Mine", await SeriesGenres("Vicious"));

        await TurnOff();
        Assert.Equal("Mine", await SeriesGenres("Vicious"));
        Assert.Equal("Original", await BookGenres("Vicious"));
    }

    [Fact]
    public async Task ReplacesTheGenresAgain_WhenAScanResetThem()
    {
        await SetupLibrary();
        RespondWithMappings(("1", "Vicious", "Fantasy", 8));
        await Sync();
        await SetSeriesGenres("Vicious", "From the file", false);

        await Sync();
        Assert.Equal("Fantasy", await SeriesGenres("Vicious"));

        await TurnOff();
        Assert.Equal("From the file", await SeriesGenres("Vicious"));
    }

    [Fact]
    public async Task OnlyLooksUpNewBooks()
    {
        await SetupLibrary();
        RespondWithMappings(("1", "Vicious", "Fantasy", 8));
        await Sync();
        RestartHardcover();

        await Sync();

        Hardcover.ShouldNotHaveMadeACall();
        Assert.Equal("Fantasy", await SeriesGenres("Vicious"));
    }

    [Fact]
    public async Task LooksABookUpAgain_WhenItGetsALinkToGoodreads()
    {
        await SetupLibrary();
        await Sync();
        RestartHardcover();
        await Context.Chapter.Where(c => c.TitleName == "Hyperion").ExecuteUpdateAsync(s => s.SetProperty(c => c.WebLinks, "https://www.goodreads.com/book/show/77566"));
        RespondWithMappings(("77566", "Hyperion", "Space Opera", 8));

        await Sync();

        Assert.Equal("Space Opera", await SeriesGenres("Hyperion"));
        Hardcover.ShouldHaveMadeACall().Times(1);
    }

    [Theory]
    [InlineData("Hyperion", "Space Opera")]
    [InlineData("Baron Wenckheim's Homecoming", "Original")]
    public async Task FindsBooksByIsbn_UnlessItBelongsToAnotherBook(string title, string genres)
    {
        await SetupLibrary();
        await Context.Chapter.Where(c => c.TitleName == "Hyperion").ExecuteUpdateAsync(s => s.SetProperty(c => c.ISBN, "978-0-553-28368-6"));
        Respond("editions(", new { editions = new[] { new { isbn_13 = "9780553283686", isbn_10 = (string?) null, book = Book(title, genres: [("Space Opera", 5)]) } } });

        await Sync();

        Assert.Equal(genres, await SeriesGenres("Hyperion"));
    }

    [Theory]
    [InlineData("Hyperion", "Dan Simmons", "Space Opera")]
    [InlineData("Hyperion", "Friedrich Hölderlin", "Original")]
    [InlineData("The Fall of Hyperion", "Dan Simmons", "Original")]
    public async Task FindsBooksByTitleAndAuthor(string title, string author, string genres)
    {
        await SetupLibrary();
        RespondWithSearch("Hyperion Dan Simmons", SearchResult(title, author, genres: "Space Opera"));

        await Sync();

        Assert.Equal(genres, await SeriesGenres("Hyperion"));
    }

    [Fact]
    public async Task PrefersTheBookWithMostReaders()
    {
        await SetupLibrary();
        Respond("book_mappings(", new
        {
            book_mappings = new[]
            {
                new { external_id = "1", book = new { id = 1, slug = "a", title = "Vicious", users_count = 3, cached_tags = new { Genre = new[] { new { tag = "Horror", count = 5 } } } } },
                new { external_id = "1", book = new { id = 2, slug = "b", title = "Vicious", users_count = 300, cached_tags = new { Genre = new[] { new { tag = "Fantasy", count = 5 } } } } }
            }
        });

        await Sync();

        Assert.Equal("Fantasy", await SeriesGenres("Vicious"));
    }

    [Fact]
    public async Task StopsWhenHardcoverRejectsTheKey()
    {
        await SetupLibrary();
        Hardcover.ForCallsTo("*").RespondWith("""{"error":"invalid_token"}""", 401);

        await Sync();

        Hardcover.ShouldHaveMadeACall().Times(1);
        Assert.Equal((5, 0, 0, true), await Status());
        Assert.Equal("Original", await SeriesGenres("Vicious"));
    }

    [Fact]
    public async Task DoesNothingWithoutAKey()
    {
        await SetupLibrary(apiKey: string.Empty);

        await Sync();

        Hardcover.ShouldNotHaveMadeACall();
        Assert.Null((await GetStatus()).LastRunUtc);
    }

    [Fact]
    public async Task DoesNothing_WhenItWasNeverTurnedOn()
    {
        await SetupLibrary();
        await TurnOff();

        Hardcover.ShouldNotHaveMadeACall();
        Assert.Equal("Original", await SeriesGenres("Vicious"));
        Assert.False(FileSystem.File.Exists(StateFile));
    }

    [Fact]
    public async Task UpdatesTheAutoSmartFilters()
    {
        await SetupLibrary();
        await CreateAutoSmartFilters().UpdateSettings(UserId, new AutoSmartFilterDto { IsEnabled = true, Count = 2 });
        RespondWithMappings(("1", "Vicious", "Fantasy", 8));

        await Sync();

        Assert.Equal(["Currently Reading", "Original", "Fantasy"], await Context.AppUserSmartFilter.OrderBy(f => f.Id).Select(f => f.Name).ToListAsync());
    }

    private void RespondWithMappings(params (string GoodreadsId, string Title, string Genre, int Votes)[] genres)
    {
        Respond("book_mappings(", new
        {
            book_mappings = genres.GroupBy(g => (g.GoodreadsId, g.Title)).Select(g => new
            {
                external_id = g.Key.GoodreadsId,
                book = Book(g.Key.Title, int.Parse(g.Key.GoodreadsId), genres: g.Select(b => (b.Genre, b.Votes)).ToArray())
            })
        });
    }

    private async Task Sync() => await CreateService().Sync();

    private async Task TurnOff()
    {
        await TurnOn(genres: false);
        await CreateService().Sync();
    }

    private async Task<(int Books, int Checked, int Replaced, bool HasFailed)> Status()
    {
        var status = await GetStatus();
        Assert.NotNull(status.LastRunUtc);
        return (status.BookCount, status.CheckedCount, status.GenreCount, status.HasFailed);
    }

    private async Task<string> SeriesGenres(string name)
    {
        return Join(await Context.Series.AsNoTracking().Where(s => s.Name == name).SelectMany(s => s.Metadata.Genres).Select(g => g.Title).ToListAsync());
    }

    private async Task<string> BookGenres(string title)
    {
        return Join(await Context.Chapter.AsNoTracking().Where(c => c.TitleName == title).SelectMany(c => c.Genres).Select(g => g.Title).ToListAsync());
    }

    private static string Join(IEnumerable<string> genres) => string.Join(", ", genres.Order());

    private Task<List<string>> LockedSeries() => Context.Series.Where(s => s.Metadata.GenresLocked).Select(s => s.Name).ToListAsync();

    private async Task SetSeriesGenres(string name, string genre, bool isLocked)
    {
        Context.ChangeTracker.Clear();
        await new LibraryBookRepository(Context).SetSeriesGenresAsync(await SeriesId(name), [genre], isLocked);
    }

    private async Task SetupLibrary(string apiKey = "good-key")
    {
        await SetupLibrary(apiKey,
            CreateSeries("Vicious", new LibraryBook("Vicious", "V. E. Schwab", "1")),
            CreateSeries("Hyperion", new LibraryBook("Hyperion", "Dan Simmons")),
            CreateSeries("Nexus", new LibraryBook("Nexus", "Yuval Noah Harari")),
            CreateSeries("The Expanse", new LibraryBook("Leviathan Wakes", "James S. A. Corey", "2"), new LibraryBook("Caliban's War", "James S. A. Corey", "3")));

        Context.ChangeTracker.Clear();
        var genre = new GenreBuilder("Original").Build();
        foreach (var series in await Context.Series.Include(s => s.Metadata).ThenInclude(m => m.Genres).Include(s => s.Volumes).ThenInclude(v => v.Chapters).ThenInclude(c => c.Genres).ToListAsync())
        {
            series.Metadata.Genres = [genre];
            foreach (var chapter in series.Volumes.SelectMany(v => v.Chapters)) chapter.Genres = [genre];
        }
        await Context.SaveChangesAsync();
        await TurnOn(genres: true);
    }
}
