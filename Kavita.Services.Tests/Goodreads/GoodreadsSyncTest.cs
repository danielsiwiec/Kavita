using Flurl.Http.Testing;
using Kavita.Models.DTOs.Goodreads;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Services.BookSync;
using Kavita.Services.Goodreads;
using Kavita.Services.Tests.BookSync;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.Goodreads;

/// <summary>
/// Runs the whole sync against a small library and a small Goodreads
/// </summary>
public abstract class GoodreadsSyncTest(ITestOutputHelper outputHelper) : BookSyncTest(outputHelper), IDisposable
{
    protected const int ProfileId = 12345678;

    protected sealed record Shelved(string Title, string Shelf = "to-read", int? BookId = null);

    private protected static readonly GoodreadsPages.Book[] Catalog =
    [
        new(100, "Vicious", "V. E. Schwab", 4.19, Isbn: "9780765335340", Genres: ["Fantasy", "Fiction", "Superheroes"]),
        new(101, "Nexus", "Yuval Noah Harari", 4.23, Isbn: "9780593734223", Genres: ["Nonfiction", "History"]),
        new(102, "Leviathan Wakes", "James S. A. Corey", 4.30, Isbn: "9780316129084", Genres: ["Science Fiction", "Space Opera"]),
        new(103, "Caliban's War", "James S. A. Corey", 4.40, Isbn: "9780316129060", Genres: ["Science Fiction"]),
        new(104, "Somewhere Else", "Nobody")
    ];

    protected HttpTest Goodreads { get; private set; } = new();
    /// <summary>
    /// What the user has on the shelves there
    /// </summary>
    protected List<Shelved> Shelves { get; } = [];
    protected bool HidesPages { get; set; }
    protected bool IsDown { get; set; }

    protected static string StateFile => ConfigDirectory + GoodreadsStateFile.FileName;

    public void Dispose() => Goodreads.Dispose();

    /// <summary>
    /// The catalog also has a comic and a book the user has no access to, neither of which is ever looked up
    /// </summary>
    protected Task SetupLibrary()
    {
        return SetupLibrary(
            CreateSeries("Vicious", new LibraryBook("Vicious", "V. E. Schwab")),
            CreateSeries("Nexus", new LibraryBook("Nexus", "Yuval Noah Harari")),
            CreateSeries("The Expanse", new LibraryBook("Leviathan Wakes", "James S. A. Corey"), new LibraryBook("Caliban's War", "James S. A. Corey")),
            CreateSeries("A Magazine", new LibraryBook("A Magazine", "Editors")));
    }

    protected async Task TurnOn(bool ratings = false, bool genres = false, bool wantToRead = false, bool progress = false, int profile = ProfileId)
    {
        await CreateSettingsStore().Save(new GoodreadsSettingsDto
        {
            UserId = profile, SyncRatings = ratings, SyncGenres = genres, SyncWantToRead = wantToRead, SyncProgress = progress
        });
    }

    protected Task Sync()
    {
        RestartGoodreads();
        return CreateService().Sync();
    }

    protected async Task<GoodreadsSyncDto> GetStatus()
    {
        var status = await CreateService().GetStatus();
        Assert.False(status.IsRunning);
        return status;
    }

    protected GoodreadsSyncService CreateService()
    {
        Context.ChangeTracker.Clear();
        var client = new GoodreadsClient { MinInterval = TimeSpan.Zero, PauseAfterFailure = TimeSpan.Zero };
        var list = new WantToReadList(UnitOfWork);
        var wantToRead = new GoodreadsWantToReadSync(UnitOfWork, list, Substitute.For<ILogger<GoodreadsWantToReadSync>>());

        return new GoodreadsSyncService(UnitOfWork, new BookSyncSettings(UnitOfWork), Repository, new GoodreadsBookFinder(client, Substitute.For<ILogger<GoodreadsBookFinder>>()),
            new GoodreadsShelfReader(client), new RatingWriter(Repository), new GenreWriter(Repository), wantToRead, list, ProgressReader,
            new GoodreadsToDoList(ProgressReader, wantToRead), CreateAutoSmartFilters(), GoodreadsState, HardcoverState, Substitute.For<ILogger<GoodreadsSyncService>>());
    }

    /// <summary>
    /// Forgets the calls, and answers with what the test changed since
    /// </summary>
    private void RestartGoodreads()
    {
        Goodreads.Dispose();
        Goodreads = new HttpTest();
        if (IsDown)
        {
            Goodreads.RespondWith("down", 503);
            return;
        }

        foreach (var shelf in new[] { "to-read", "currently-reading", "read" })
        {
            var books = Shelves.Where(b => b.Shelf == shelf).Select(ToWidget).ToList();
            Goodreads.ForCallsTo("*/review/custom_widget/*").WithQueryParam("shelf", shelf).WithQueryParam("order", "d").RespondWith(GoodreadsWidget.Script(books, shelf));
            Goodreads.ForCallsTo("*/review/custom_widget/*").WithQueryParam("shelf", shelf).WithQueryParam("order", "a").RespondWith(GoodreadsWidget.Script(Enumerable.Reverse(books), shelf));
        }

        foreach (var book in Catalog)
        {
            Goodreads.ForCallsTo("*/book/auto_complete*").WithQueryParam("q", $"{book.Title}*").RespondWith(GoodreadsPages.Search(book));
            if (HidesPages) Goodreads.ForCallsTo($"*/book/show/{book.Id}").RespondWith(string.Empty, 202);
            else Goodreads.ForCallsTo($"*/book/show/{book.Id}").RespondWith(GoodreadsPages.Page(book));
        }

        Goodreads.ForCallsTo("*/book/auto_complete*").RespondWith("[]");
        Goodreads.RespondWith("gone", 404);
    }

    private static GoodreadsWidget.ShelvedBook ToWidget(Shelved shelved, int index)
    {
        var book = Catalog.First(b => b.Title == shelved.Title);
        return new GoodreadsWidget.ShelvedBook(book.Title, book.Author, shelved.BookId ?? book.Id, 8_000_000_000 + index);
    }
}
