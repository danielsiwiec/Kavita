using Kavita.Models.Builders;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Services.Hardcover;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.Goodreads;

/// <summary>
/// Ratings, links and genres
/// </summary>
public sealed class GoodreadsLibraryTests(ITestOutputHelper outputHelper) : GoodreadsSyncTest(outputHelper)
{
    [Fact]
    public async Task RatesAndLinksBooksAndSeries()
    {
        await SetupLibrary();
        await TurnOn(ratings: true, profile: 0);

        await Sync();

        Assert.Equal([("Nexus", 4.23f), ("The Expanse", 4.35f), ("Vicious", 4.19f)], await SeriesRatings());
        Assert.Equal([("Caliban's War", 4.4f), ("Leviathan Wakes", 4.3f), ("Nexus", 4.23f), ("Vicious", 4.19f)], await BookRatings());
        Assert.Equal("https://www.goodreads.com/book/show/100-vicious", await SeriesLinks("Vicious"));
        Assert.Equal("https://www.goodreads.com/book/show/102-leviathan-wakes", await BookLinks("Leviathan Wakes"));
        Assert.Equal((5, 5, 4, 4, 0, false), await Status());
        Goodreads.ShouldNotHaveCalled("*/book/show/*");
        Goodreads.ShouldNotHaveCalled("*/review/*");
    }

    [Fact]
    public async Task LooksUpEveryBookOnce()
    {
        await SetupLibrary();
        await TurnOn(ratings: true, genres: true);

        await Sync();
        await Sync();

        Goodreads.ShouldNotHaveMadeACall();
        Assert.Equal((5, 5, 4, 4, 4, false), await Status());
    }

    [Fact]
    public async Task ReplacesGenres_AndPutsThemBack()
    {
        await SetupLibrary();
        await SetGenres("Original");
        await TurnOn(genres: true);

        await Sync();

        Assert.Equal("Fantasy, Superheroes", await BookGenres("Vicious"));
        Assert.Equal("Fantasy, Superheroes", await SeriesGenres("Vicious"));
        Assert.Equal("Science Fiction, Space Opera", await SeriesGenres("The Expanse"));
        Assert.Equal("Original", await SeriesGenres("A Magazine"));

        await TurnOn();
        await Sync();

        Assert.Equal("Original", await SeriesGenres("Vicious"));
        Assert.Equal("Original", await BookGenres("Leviathan Wakes"));
        Goodreads.ShouldNotHaveMadeACall();
    }

    [Fact]
    public async Task KeepsGenres_WhileGoodreadsHidesItsPages()
    {
        await SetupLibrary();
        await SetGenres("Original");
        await TurnOn(ratings: true, genres: true);
        HidesPages = true;

        await Sync();

        Assert.Equal("Original", await SeriesGenres("Vicious"));
        Assert.Equal(3, (await SeriesRatings()).Count);
        Assert.Equal((5, 5, 4, 4, 0, true), await Status());

        // Later, only the pages are missing
        HidesPages = false;
        await Sync();

        Assert.Equal("Fantasy, Superheroes", await SeriesGenres("Vicious"));
        Goodreads.ShouldNotHaveCalled("*/book/auto_complete*");
        Assert.Equal((5, 5, 4, 4, 4, false), await Status());
    }

    [Fact]
    public async Task DoesNotSearchAgain_WhilePagesStayHidden()
    {
        await SetupLibrary();
        await TurnOn(genres: true);
        HidesPages = true;
        await Sync();

        await Sync();

        Goodreads.ShouldHaveCalled("*/book/show/*").Times(1);
        Assert.True(Goodreads.CallLog.Count(c => c.Request.Url.Path.Contains("auto_complete")) <= 1);
    }

    [Fact]
    public async Task GivesUp_WhenGoodreadsIsDown_AndContinuesLater()
    {
        await SetupLibrary();
        await TurnOn(ratings: true);
        IsDown = true;

        await Sync();

        Assert.Empty(await SeriesRatings());
        Assert.Equal((5, 0, 0, 0, 0, true), await Status());

        IsDown = false;
        await Sync();

        Assert.Equal((5, 5, 4, 4, 0, false), await Status());
    }

    [Fact]
    public async Task ReadsThePageTheFileLinksTo()
    {
        await SetupLibrary(CreateSeries("Vicious", new LibraryBook("Vicious", "V. E. Schwab", "100")));
        await TurnOn(genres: true);

        await Sync();

        Goodreads.ShouldHaveCalled("https://www.goodreads.com/book/show/100").Times(1);
        Goodreads.ShouldNotHaveCalled("*/book/auto_complete*");
    }

    [Fact]
    public async Task TakesOverFromHardcover()
    {
        await SetupLibrary();
        await SetGenres("Original");
        await WriteLikeHardcover();
        await TurnOn(ratings: true, genres: true);

        await Sync();

        // The Id was in the file, before Hardcover replaced the link
        Goodreads.ShouldHaveCalled("https://www.goodreads.com/book/show/100").Times(1);
        Assert.Equal(4.19f, (await SeriesRatings()).Single(r => r.Item1 == "Vicious").Item2);
        Assert.Equal("https://www.goodreads.com/book/show/100-vicious", await SeriesLinks("Vicious"));
        Assert.Equal("Fantasy, Superheroes", await SeriesGenres("Vicious"));
        var hardcover = await HardcoverState.Load(default);
        Assert.Empty(hardcover.SeriesRatings);
        Assert.Empty(hardcover.SeriesLinks);
        Assert.False(hardcover.HasReplacedGenres);
        Assert.Single(hardcover.Lookups);

        await TurnOn();
        await Sync();

        Assert.Equal("Original", await SeriesGenres("Vicious"));
    }

    [Fact]
    public async Task KeepsWhatHardcoverWrote_WhileGoodreadsIsDown()
    {
        await SetupLibrary();
        await SetGenres("Original");
        await WriteLikeHardcover();
        await TurnOn(ratings: true, genres: true);
        IsDown = true;

        await Sync();

        Assert.Equal([("Vicious", 3.83f)], await SeriesRatings());
        Assert.Equal("From Hardcover", await SeriesGenres("Vicious"));
        Assert.Equal("https://hardcover.app/books/vicious", await SeriesLinks("Vicious"));
        Assert.Equal((5, 0, 0, 0, 0, true), await Status());

        // Hardcover's page was opened again, so everything is as it was
        await CreateSettingsStore().Save(new HardcoverSettingsDto { SyncGenres = false });
        await TurnOn();
        await Sync();

        Assert.Equal("Original", await SeriesGenres("Vicious"));
    }

    private async Task WriteLikeHardcover()
    {
        var seriesId = await SeriesId("Vicious");
        var chapterId = await Context.Chapter.Where(c => c.TitleName == "Vicious").Select(c => c.Id).SingleAsync();
        await Repository.SetSeriesRatingAsync(UserId, seriesId, 3.83f);
        await Repository.SetSeriesWebLinksAsync(seriesId, "https://hardcover.app/books/vicious");
        await Repository.SetSeriesGenresAsync(seriesId, ["From Hardcover"], true);
        await Repository.SetChapterGenresAsync(chapterId, ["From Hardcover"], true);

        var state = new HardcoverSyncState();
        state.AddLookup(new LibraryBookDto { SeriesId = seriesId, SeriesName = "Vicious", ChapterId = chapterId, Title = "Vicious", WebLinks = "https://www.goodreads.com/book/show/100" }, null);
        state.SeriesRatings[seriesId] = 3.83f;
        state.SeriesLinks[seriesId] = "https://hardcover.app/books/vicious";
        state.SeriesGenres[seriesId] = new(["Original"], ["From Hardcover"]);
        state.ChapterGenres[chapterId] = new(["Original"], ["From Hardcover"]);
        await HardcoverState.Save(state, default);
    }

    private async Task SetGenres(string title)
    {
        Context.ChangeTracker.Clear();
        var genre = new GenreBuilder(title).Build();
        foreach (var series in await Context.Series.Include(s => s.Metadata).ThenInclude(m => m.Genres).Include(s => s.Volumes).ThenInclude(v => v.Chapters).ThenInclude(c => c.Genres).ToListAsync())
        {
            series.Metadata.Genres = [genre];
            foreach (var chapter in series.Volumes.SelectMany(v => v.Chapters)) chapter.Genres = [genre];
        }

        await Context.SaveChangesAsync();
    }

    private async Task<(int Books, int Checked, int Found, int Rated, int Genres, bool HasFailed)> Status()
    {
        var status = await GetStatus();
        Assert.NotNull(status.LastRunUtc);
        return (status.BookCount, status.CheckedCount, status.FoundCount, status.RatedCount, status.GenreCount, status.HasFailed);
    }
}
