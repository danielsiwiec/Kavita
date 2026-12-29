using System.IO.Abstractions.TestingHelpers;
using System.Text.Json;
using Flurl.Http.Testing;
using Kavita.API.Database;
using Kavita.API.Services.Reading;
using Kavita.API.Services.SignalR;
using Kavita.Common.Extensions;
using Kavita.Database;
using Kavita.Database.Repositories;
using Kavita.Database.Tests;
using Kavita.Models.Builders;
using Kavita.Models.Constants;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Services.Builders;
using Kavita.Services.Hardcover;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.Hardcover;

/// <summary>
/// Runs the whole sync against a small library and answers written by the test
/// </summary>
/// <remarks>Only one sync runs at a time, so these tests don't run in parallel</remarks>
[Collection("Hardcover sync")]
public abstract class HardcoverSyncTest(ITestOutputHelper outputHelper) : AbstractDbTest(outputHelper), IDisposable
{
    private const string EmptyAnswer = """{"data":{"books":[],"book_mappings":[],"editions":[],"search":{"results":{"hits":[]}}}}""";

    protected MockFileSystem FileSystem { get; } = CreateFileSystem();
    protected HttpTest Hardcover { get; private set; } = CreateEmptyHardcover();
    protected IUnitOfWork UnitOfWork { get; private set; } = null!;
    protected DataContext Context { get; private set; } = null!;
    protected int UserId { get; private set; }
    /// <summary>
    /// Knows nothing better than the pages, unless a test says so
    /// </summary>
    protected IBookProgressService BookProgress { get; } = Substitute.For<IBookProgressService>();
    protected static string StateFile => ConfigDirectory + HardcoverStateFile.FileName;

    public void Dispose() => Hardcover.Dispose();

    protected sealed record LibraryBook(string Title, string Author, string? GoodreadsId = null);

    protected static object Book(string title, int id = 1, double rating = 0, int ratings = 100, params (string Tag, int Count)[] genres)
    {
        return new
        {
            id, title, rating, slug = GetSlug(title), users_count = 10, ratings_count = ratings,
            cached_tags = new { Genre = genres.Select(g => new { tag = g.Tag, count = g.Count }) }
        };
    }

    protected static object SearchResult(string title, string author, int id = 1, double rating = 0, int ratings = 100, params string[] genres)
    {
        return new { document = new { id = $"{id}", title, rating, slug = GetSlug(title), users_count = 10, ratings_count = ratings, author_names = new[] { author }, genres } };
    }

    protected static string GetSlug(string title) => title.ToLowerInvariant().Replace(' ', '-').Replace("'", string.Empty);

    protected void Respond(string query, object data, string variables = "")
    {
        Hardcover.ForCallsTo("*").WithRequestBody($"*{query}*{variables}*").RespondWith(JsonSerializer.Serialize(new { data }));
    }

    protected void RespondWithSearch(string text, params object[] hits) => Respond("search(", new { search = new { results = new { hits } } }, $"\"text\":\"{text.Replace("'", "\\u0027")}");

    /// <summary>
    /// Forgets the calls and the books. Has no effect on a test that calls it in another async method
    /// </summary>
    protected void RestartHardcover()
    {
        Hardcover.Dispose();
        Hardcover = CreateEmptyHardcover();
    }

    private static HttpTest CreateEmptyHardcover()
    {
        var hardcover = new HttpTest();
        hardcover.RespondWith(EmptyAnswer);
        return hardcover;
    }

    protected void AgeLookups()
    {
        FileSystem.File.WriteAllText(StateFile, FileSystem.File.ReadAllText(StateFile).Replace($"\"CheckedUtc\": \"{DateTime.UtcNow.Year}", "\"CheckedUtc\": \"2020"));
    }

    protected Task<int> SeriesId(string name) => Context.Series.Where(s => s.Name == name).Select(s => s.Id).SingleAsync();

    protected async Task<HardcoverSyncDto> GetStatus()
    {
        var status = await CreateService().GetStatus();
        Assert.False(status.IsRunning);
        return status;
    }

    protected Task TurnOn(bool ratings = false, bool genres = false, bool wantToRead = false, bool progress = false, bool highlights = false)
    {
        return CreateSettings().UpdateSyncSettings(new HardcoverSyncSettingsDto(ratings, genres, wantToRead, progress, highlights));
    }

    protected AutoSmartFilterService CreateAutoSmartFilters() => new(UnitOfWork, Substitute.For<IEventHub>());

    protected HardcoverSyncService CreateService()
    {
        Context.ChangeTracker.Clear();
        var client = new HardcoverClient { MinInterval = TimeSpan.Zero };
        var repository = new LibraryBookRepository(Context);
        var stateFile = new HardcoverStateFile(new DirectoryService(Substitute.For<ILogger<DirectoryService>>(), FileSystem), Substitute.For<ILogger<HardcoverStateFile>>());

        var shelf = new HardcoverShelf(client);

        return new HardcoverSyncService(UnitOfWork, CreateSettings(), repository, new HardcoverBookFinder(client), new HardcoverRatingWriter(repository, stateFile),
            new HardcoverGenreWriter(repository, stateFile), new HardcoverWantToReadSync(UnitOfWork, shelf, Substitute.For<ILogger<HardcoverWantToReadSync>>()),
            new HardcoverProgressSync(repository, BookProgress, shelf, stateFile, Substitute.For<ILogger<HardcoverProgressSync>>()),
            new HardcoverHighlightSync(UnitOfWork, repository, BookProgress, CreateSettings(), new HardcoverJournal(client), stateFile, Substitute.For<ILogger<HardcoverHighlightSync>>()),
            CreateAutoSmartFilters(), stateFile, Substitute.For<ILogger<HardcoverSyncService>>());
    }

    private HardcoverService CreateSettings()
    {
        Context.ChangeTracker.Clear();
        return new HardcoverService(UnitOfWork, new HardcoverClient { MinInterval = TimeSpan.Zero }, Substitute.For<ILogger<HardcoverService>>());
    }

    protected async Task SetupLibrary(string apiKey, params Series[] series)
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

        await SaveKey(apiKey);
    }

    protected async Task SaveKey(string apiKey)
    {
        Context.ChangeTracker.Clear();
        await UnitOfWork.SettingsRepository.UpdateSettingAsync(ServerSettingKey.HardcoverSettings, JsonSerializer.Serialize(await CreateSettings().GetSettings() with { ApiKey = apiKey }));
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
}
