using Kavita.Models.Builders;
using Kavita.Models.Entities.User;
using Kavita.Services.Builders;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.Hardcover;

public sealed class HardcoverRatingTests(ITestOutputHelper outputHelper) : HardcoverSyncTest(outputHelper)
{
    [Fact]
    public async Task RatesEveryBook_AndItsSeriesWithTheAverage()
    {
        await SetupLibrary();

        await Sync(("Vicious", 4.19), ("Leviathan Wakes", 4.30), ("Caliban's War", 4.40));

        Assert.Equal([("The Expanse", 4.35f), ("Vicious", 4.19f)], await SeriesRatings());
        Assert.Equal([("Caliban's War", 4.4f), ("Leviathan Wakes", 4.3f), ("Vicious", 4.19f)], await BookRatings());
    }

    [Fact]
    public async Task ReplacesAverages()
    {
        await SetupLibrary();
        await Rate("Vicious", 4.03f);

        await Sync(("Vicious", 4.19));

        Assert.Equal([("Vicious", 4.19f)], await SeriesRatings());
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(2f)]
    [InlineData(4.5f)]
    public async Task KeepsTheStarsOfTheUser(float stars)
    {
        await SetupLibrary();
        await Rate("Vicious", stars);

        await Sync(("Vicious", 4.19));

        Assert.Equal([("Vicious", stars)], await SeriesRatings());
    }

    [Fact]
    public async Task KeepsTheReviewOfTheUser()
    {
        await SetupLibrary();
        Context.AppUserRating.Add(new AppUserRating { AppUserId = UserId, SeriesId = await SeriesId("Vicious"), Review = "Loved it" });
        await Context.SaveChangesAsync();

        await Sync(("Vicious", 4.19));

        var rating = await Context.AppUserRating.AsNoTracking().SingleAsync();
        Assert.Equal(("Loved it", 4.19f, true), (rating.Review, rating.Rating, rating.HasBeenRated));
    }

    [Fact]
    public async Task UpdatesOldRatings_EvenWholeStarsItWrote()
    {
        await SetupLibrary();
        await Sync(("Vicious", 4.00));
        AgeLookups();

        await Sync(("Vicious", 4.02));

        Assert.Equal([("Vicious", 4.02f)], await SeriesRatings());
        Assert.Equal([("Vicious", 4.02f)], await BookRatings());
    }

    [Theory]
    [InlineData(5f)]
    [InlineData(0f)]
    public async Task KeepsStarsGivenOrClearedAfterwards(float stars)
    {
        await SetupLibrary();
        await Sync(("Vicious", 4.19));
        await Rate("Vicious", stars);
        AgeLookups();

        await Sync(("Vicious", 4.21));

        Assert.Equal([("Vicious", stars)], await SeriesRatings());
    }

    [Fact]
    public async Task LeavesARatingOff_WhenTheUserClearedIt()
    {
        await SetupLibrary();
        await Sync(("Vicious", 4.19));
        await Context.AppUserRating.ExecuteDeleteAsync();

        await Sync(("Vicious", 4.19));

        Assert.Empty(await SeriesRatings());
    }

    [Fact]
    public async Task LooksUpEachBookOnce_UntilItsMetadataIsCorrected()
    {
        await SetupLibrary();
        await Sync(("Vicious", 4.19));

        await Sync(("Nexus", 4.12));
        Hardcover.ShouldNotHaveMadeACall();

        await Context.Chapter.Where(c => c.TitleName == "Nexsus").ExecuteUpdateAsync(s => s.SetProperty(c => c.TitleName, "Nexus"));
        await Sync(("Nexus", 4.12));

        Assert.Equal([("Nexus", 4.12f), ("Vicious", 4.19f)], await SeriesRatings());
        Hardcover.ShouldHaveCalled("*").Times(1);
    }

    [Fact]
    public async Task LinksBooks_AndSeriesOfOneBook()
    {
        await SetupLibrary();
        await SetSeriesLinks("Vicious", "https://example.com/vicious");

        await Sync(("Vicious", 4.19), ("Leviathan Wakes", 4.30), ("Caliban's War", 4.40));

        Assert.Equal($"https://example.com/vicious,{Link("Vicious")}", await SeriesLinks("Vicious"));
        Assert.Equal(Link("Vicious"), await BookLinks("Vicious"));
        Assert.Equal(Link("Caliban's War"), await BookLinks("Caliban's War"));
        Assert.Empty(await SeriesLinks("The Expanse"));
        Assert.Empty(await SeriesLinks("Hyperion"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://www.goodreads.com/book/show/999")]
    public async Task LinksABookAgain_AfterAScanResetIt(string linkInTheFile)
    {
        await SetupLibrary();
        await Sync(("Vicious", 4.19));
        await SetBookLinks("Vicious", linkInTheFile);

        await Sync();

        Assert.Equal(Link("Vicious"), await BookLinks("Vicious"));
        if (linkInTheFile.Length == 0) Hardcover.ShouldNotHaveMadeACall();
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://www.goodreads.com/book/show/999")]
    public async Task KeepsTheSeriesLinkOfTheUser(string links)
    {
        await SetupLibrary();
        await Sync(("Vicious", 4.19));
        await SetSeriesLinks("Vicious", links);

        await Sync();

        Assert.Equal(links, await SeriesLinks("Vicious"));
    }

    [Theory]
    [InlineData("Vengeful", false)]
    [InlineData("Vicious", true)]
    public async Task KeepsTheLinkOfASeries_AsLongAsItIsOneBook(string addedTitle, bool keepsLink)
    {
        await SetupLibrary();
        await Sync(("Vicious", 4.19));
        var volume = await Context.Volume.Include(v => v.Chapters).FirstAsync(v => v.Series.Name == "Vicious");
        var chapter = new ChapterBuilder("2").WithPages(10).Build();
        chapter.TitleName = addedTitle;
        volume.Chapters.Add(chapter);
        await Context.SaveChangesAsync();

        await Sync();

        Assert.Equal(keepsLink ? Link("Vicious") : string.Empty, await SeriesLinks("Vicious"));
    }

    [Fact]
    public async Task ReplacesTheLinkToGoodreads()
    {
        await SetupLibrary();
        await SetBookLinks("Vicious", "https://www.goodreads.com/book/show/1,https://example.com/vicious");

        await Sync(("Vicious", 4.19));

        Assert.Equal($"https://example.com/vicious,{Link("Vicious")}", await BookLinks("Vicious"));
    }

    /// <summary>
    /// They come from another catalog, and are better than nothing
    /// </summary>
    [Fact]
    public async Task KeepsAveragesAndLinksOfBooksItDoesNotFind()
    {
        await SetupLibrary();
        await Rate("Vicious", 4.03f);
        await SetSeriesLinks("Vicious", "https://www.goodreads.com/book/show/1");

        await Sync();

        Assert.Equal([("Vicious", 4.03f)], await SeriesRatings());
        Assert.Equal("https://www.goodreads.com/book/show/1", await SeriesLinks("Vicious"));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public async Task IgnoresTheAverageOfAFewRatings(int ratings, bool isRated)
    {
        await SetupLibrary();
        RespondWithSearch("Vicious", SearchResult("Vicious", "V. E. Schwab", 100, 4.5, ratings));

        await CreateService().Sync();

        Assert.Equal(isRated ? [("Vicious", 4.5f)] : [], await SeriesRatings());
        Assert.Equal(Link("Vicious"), await BookLinks("Vicious"));
    }

    [Fact]
    public async Task SkipsABookHardcoverFailsFor_AndTriesItAgainNextTime()
    {
        await SetupLibrary();
        Hardcover.ForCallsTo("*").WithRequestBody("*\"text\":\"Vicious*").RespondWith("Bad Gateway", 502);
        RespondWithSearch("Hyperion", SearchResult("Hyperion", "Dan Simmons", 102, 4.27));

        await CreateService().Sync();
        Assert.Equal([("Hyperion", 4.27f)], await SeriesRatings());
        Assert.Equal((false, 5, 4, 1), await Status());

        await Sync(("Vicious", 4.19));
        Assert.Equal([("Hyperion", 4.27f), ("Vicious", 4.19f)], await SeriesRatings());
        Assert.Equal((false, 5, 5, 2), await Status());
    }

    [Fact]
    public async Task GivesUp_WhenHardcoverKeepsFailing()
    {
        await SetupLibrary();
        Hardcover.ForCallsTo("*").RespondWith("Bad Gateway", 502);

        await CreateService().Sync();

        Assert.Equal((true, 5, 0, 0), await Status());
        Assert.Empty(await SeriesRatings());
    }

    [Fact]
    public async Task WritesNothing_WhenOnlyGenresAreSynced()
    {
        await SetupLibrary();
        await TurnOn(genres: true);

        await Sync(("Vicious", 4.19));

        Assert.Empty(await SeriesRatings());
        Assert.Empty(await BookLinks("Vicious"));
    }

    /// <summary>
    /// Hardcover has nothing but these books
    /// </summary>
    private async Task Sync(params (string Title, double Average)[] onHardcover)
    {
        RestartHardcover();
        Respond("books(where: {id", new { books = onHardcover.Select(b => Book(b.Title, BookId(b.Title), b.Average, genres: ("Fiction", 1))) });
        foreach (var (title, average) in onHardcover)
        {
            RespondWithSearch(title, SearchResult(title, Authors[title], BookId(title), average, genres: "Fiction"));
        }

        await CreateService().Sync();
    }

    private static readonly Dictionary<string, string> Authors = new()
    {
        ["Vicious"] = "V. E. Schwab",
        ["Nexus"] = "Yuval Noah Harari",
        ["Hyperion"] = "Dan Simmons",
        ["Leviathan Wakes"] = "James S. A. Corey",
        ["Caliban's War"] = "James S. A. Corey"
    };

    private static int BookId(string title) => Authors.Keys.ToList().IndexOf(title) + 100;

    private static string Link(string title) => $"https://hardcover.app/books/{GetSlug(title)}";

    private Task<string> SeriesLinks(string name) => Context.SeriesMetadata.Where(m => m.Series.Name == name).Select(m => m.WebLinks).SingleAsync();

    private Task<string> BookLinks(string title) => Context.Chapter.Where(c => c.TitleName == title).Select(c => c.WebLinks).SingleAsync();

    private Task SetSeriesLinks(string name, string links)
    {
        return Context.SeriesMetadata.Where(m => m.Series.Name == name).ExecuteUpdateAsync(s => s.SetProperty(m => m.WebLinks, links));
    }

    private Task SetBookLinks(string title, string links)
    {
        return Context.Chapter.Where(c => c.TitleName == title).ExecuteUpdateAsync(s => s.SetProperty(c => c.WebLinks, links));
    }

    private async Task<(bool HasFailed, int Books, int Checked, int Rated)> Status()
    {
        var status = await GetStatus();
        Assert.NotNull(status.LastRunUtc);
        return (status.HasFailed, status.BookCount, status.CheckedCount, status.RatedCount);
    }

    private async Task<List<(string, float)>> SeriesRatings()
    {
        var ratings = await Context.AppUserRating.AsNoTracking().Where(r => r.HasBeenRated).Select(r => new { r.Series.Name, r.Rating }).OrderBy(r => r.Name).ToListAsync();
        return ratings.Select(r => (r.Name, r.Rating)).ToList();
    }

    private async Task<List<(string, float)>> BookRatings()
    {
        var ratings = await Context.AppUserChapterRating.AsNoTracking().Where(r => r.HasBeenRated).Select(r => new { r.Chapter.TitleName, r.Rating }).OrderBy(r => r.TitleName).ToListAsync();
        return ratings.Select(r => (r.TitleName, r.Rating)).ToList();
    }

    private async Task Rate(string seriesName, float rating)
    {
        Context.ChangeTracker.Clear();
        var seriesId = await SeriesId(seriesName);
        await Context.AppUserRating.Where(r => r.SeriesId == seriesId).ExecuteDeleteAsync();
        Context.AppUserRating.Add(new AppUserRating { AppUserId = UserId, SeriesId = seriesId, Rating = rating, HasBeenRated = true });
        await Context.SaveChangesAsync();
    }

    private async Task SetupLibrary()
    {
        await SetupLibrary("good-key",
            CreateSeries("Vicious", new LibraryBook("Vicious", "V. E. Schwab")),
            CreateSeries("Nexus", new LibraryBook("Nexsus", "Yuval Noah Harari")),
            CreateSeries("Hyperion", new LibraryBook("Hyperion", "Dan Simmons")),
            CreateSeries("The Expanse", new LibraryBook("Leviathan Wakes", "James S. A. Corey"), new LibraryBook("Caliban's War", "James S. A. Corey")));
        await TurnOn(ratings: true);
    }
}
