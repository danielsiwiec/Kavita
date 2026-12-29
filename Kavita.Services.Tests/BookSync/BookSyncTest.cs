using System.IO.Abstractions.TestingHelpers;
using System.Text.Json;
using Kavita.API.Database;
using Kavita.API.Services.Reading;
using Kavita.API.Services.SignalR;
using Kavita.Common.Extensions;
using Kavita.Database;
using Kavita.Database.Repositories;
using Kavita.Database.Tests;
using Kavita.Models.Builders;
using Kavita.Models.Constants;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Entities.Progress;
using Kavita.Models.Entities.User;
using Kavita.Services.Builders;
using Kavita.Services.BookSync;
using Kavita.Services.Goodreads;
using Kavita.Services.Hardcover;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.BookSync;

/// <summary>
/// A small library for the syncs with Hardcover and Goodreads
/// </summary>
/// <remarks>Only one sync runs at a time, so these tests don't run in parallel</remarks>
[Collection("Book sync")]
public abstract class BookSyncTest(ITestOutputHelper outputHelper) : AbstractDbTest(outputHelper)
{
    protected static readonly DateTime Started = new(2026, 11, 3, 21, 0, 0);
    protected static readonly DateTime Finished = new(2026, 11, 20, 23, 30, 0);

    protected MockFileSystem FileSystem { get; } = CreateFileSystem();
    protected IUnitOfWork UnitOfWork { get; private set; } = null!;
    protected DataContext Context { get; private set; } = null!;
    protected int UserId { get; private set; }
    /// <summary>
    /// Knows nothing better than the pages, unless a test says so
    /// </summary>
    protected IBookProgressService BookProgress { get; } = Substitute.For<IBookProgressService>();
    protected LibraryBookRepository Repository => new(Context);
    protected ReadingProgressReader ProgressReader => new(Repository, BookProgress);
    protected HardcoverStateFile HardcoverState => new(CreateDirectoryService(), Substitute.For<ILogger<HardcoverStateFile>>());
    protected GoodreadsStateFile GoodreadsState => new(CreateDirectoryService(), Substitute.For<ILogger<GoodreadsStateFile>>());

    protected sealed record LibraryBook(string Title, string Author, string? GoodreadsId = null);

    protected Task<int> SeriesId(string name) => Context.Series.Where(s => s.Name == name).Select(s => s.Id).SingleAsync();

    protected AutoSmartFilterService CreateAutoSmartFilters() => new(UnitOfWork, Substitute.For<IEventHub>());

    protected BookSyncSettings CreateSettingsStore()
    {
        Context.ChangeTracker.Clear();
        return new BookSyncSettings(UnitOfWork);
    }

    protected async Task SetupLibrary(params Series[] series)
    {
        (UnitOfWork, Context, _) = await CreateDatabase();

        var books = new LibraryBuilder("Books", LibraryType.Book).Build();
        books.Series = series.ToList();
        var comics = new LibraryBuilder("Comics", LibraryType.Comic).Build();
        comics.Series = [CreateSeries("A Comic", new LibraryBook("A Comic", "Comic Author", "1"))];
        var hidden = new LibraryBuilder("Hidden", LibraryType.Book).Build();
        hidden.Series = [CreateSeries("Hidden Book", new LibraryBook("Hidden Book", "Hidden Author", "9"))];
        Context.Library.AddRange(books, comics, hidden);

        var user = new AppUserBuilder("admin", "admin@example.com").WithRole(PolicyConstants.AdminRole).WithLibrary(books).WithLibrary(comics).Build();
        Context.AppUser.Add(user);
        await Context.SaveChangesAsync();
        UserId = user.Id;
    }

    protected static Series CreateSeries(string name, params LibraryBook[] books)
    {
        var volume = new VolumeBuilder("1");
        for (var i = 0; i < books.Length; i++)
        {
            var chapter = new ChapterBuilder($"{i + 1}")
                .WithPages(10)
                .WithPerson(new PersonBuilder(books[i].Author, $"{name}{i}".ToNormalized()).Build(), PersonRole.Writer)
                .Build();
            chapter.TitleName = books[i].Title;
            if (books[i].GoodreadsId != null) chapter.WebLinks = $"https://www.goodreads.com/book/show/{books[i].GoodreadsId}";
            volume.WithChapter(chapter);
        }

        return new SeriesBuilder(name).WithVolume(volume.Build()).Build();
    }

    protected Task<List<string>> ListInKavita()
    {
        return Context.AppUser.Where(u => u.Id == UserId).SelectMany(u => u.WantToRead).Select(w => w.Series.Name).OrderBy(n => n).ToListAsync();
    }

    protected async Task AddInKavita(string seriesName)
    {
        Context.ChangeTracker.Clear();
        var seriesId = await SeriesId(seriesName);
        var user = await Context.AppUser.Include(u => u.WantToRead).SingleAsync(u => u.Id == UserId);
        user.WantToRead.Add(new AppUserWantToRead { SeriesId = seriesId });
        await Context.SaveChangesAsync();
    }

    protected async Task RemoveInKavita(params string[] seriesNames)
    {
        Context.ChangeTracker.Clear();
        var user = await Context.AppUser.Include(u => u.WantToRead).ThenInclude(w => w.Series).SingleAsync(u => u.Id == UserId);
        user.WantToRead = user.WantToRead.Where(w => !seriesNames.Contains(w.Series.Name)).ToList();
        await Context.SaveChangesAsync();
    }

    protected async Task ReadInKavita(string title, int page)
    {
        Context.ChangeTracker.Clear();
        var chapter = await Chapter(title);
        var updated = await Context.AppUserProgresses.Where(p => p.ChapterId == chapter.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.PagesRead, page));
        if (updated > 0) return;

        Context.AppUserProgresses.Add(new AppUserProgress
        {
            AppUserId = UserId, ChapterId = chapter.Id, VolumeId = chapter.VolumeId, SeriesId = chapter.Volume.SeriesId,
            LibraryId = chapter.Volume.Series.LibraryId, PagesRead = page
        });
        await Context.SaveChangesAsync();
        await Context.AppUserProgresses.Where(p => p.ChapterId == chapter.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Created, Started));
    }

    protected async Task FinishInKavita(string title)
    {
        await ReadInKavita(title, 10);
        await AddSession(title, 10);
    }

    protected async Task AddSession(string title, int page, bool isGenerated = false)
    {
        Context.ChangeTracker.Clear();
        var chapter = await Chapter(title);
        Context.AppUserReadingSession.Add(new AppUserReadingSession
        {
            AppUserId = UserId, StartTime = Finished.AddHours(-1), EndTime = Finished, IsActive = false, IsGenerated = isGenerated,
            ActivityData =
            [
                new AppUserReadingSessionActivityData
                {
                    ChapterId = chapter.Id, VolumeId = chapter.VolumeId, SeriesId = chapter.Volume.SeriesId, LibraryId = chapter.Volume.Series.LibraryId,
                    EndPage = page, StartTime = Finished.AddHours(-1), EndTime = Finished
                }
            ]
        });
        await Context.SaveChangesAsync();
    }

    protected Task<Chapter> Chapter(string title)
    {
        return Context.Chapter.AsNoTracking().Include(c => c.Volume).ThenInclude(v => v.Series).SingleAsync(c => c.TitleName == title);
    }

    protected async Task<List<(string, float)>> SeriesRatings()
    {
        var ratings = await Context.AppUserRating.AsNoTracking().Where(r => r.HasBeenRated).Select(r => new { r.Series.Name, r.Rating }).OrderBy(r => r.Name).ToListAsync();
        return ratings.Select(r => (r.Name, r.Rating)).ToList();
    }

    protected async Task<List<(string, float)>> BookRatings()
    {
        var ratings = await Context.AppUserChapterRating.AsNoTracking().Where(r => r.HasBeenRated).Select(r => new { r.Chapter.TitleName, r.Rating }).OrderBy(r => r.TitleName).ToListAsync();
        return ratings.Select(r => (r.TitleName, r.Rating)).ToList();
    }

    protected Task<string> SeriesLinks(string name) => Context.SeriesMetadata.Where(m => m.Series.Name == name).Select(m => m.WebLinks).SingleAsync();

    protected Task<string> BookLinks(string title) => Context.Chapter.Where(c => c.TitleName == title).Select(c => c.WebLinks).SingleAsync();

    protected async Task<string> SeriesGenres(string name)
    {
        return Join(await Context.Series.AsNoTracking().Where(s => s.Name == name).SelectMany(s => s.Metadata.Genres).Select(g => g.Title).ToListAsync());
    }

    protected async Task<string> BookGenres(string title)
    {
        return Join(await Context.Chapter.AsNoTracking().Where(c => c.TitleName == title).SelectMany(c => c.Genres).Select(g => g.Title).ToListAsync());
    }

    private static string Join(IEnumerable<string> genres) => string.Join(", ", genres.Order());

    private DirectoryService CreateDirectoryService() => new(Substitute.For<ILogger<DirectoryService>>(), FileSystem);
}
