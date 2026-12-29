using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Hangfire;
using Kavita.API.Database;
using Kavita.API.Repositories;
using Kavita.API.Services;
using Kavita.Models.DTOs.Goodreads;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Services.BookSync;
using Kavita.Services.Hardcover;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Goodreads;

/// <remarks>
/// Looking up a library takes half an hour. The lock is only held in between, so that the sync with Hardcover does not have to wait
/// </remarks>
public class GoodreadsSyncService(
    IUnitOfWork unitOfWork,
    BookSyncSettings settingsStore,
    ILibraryBookRepository libraryBookRepository,
    GoodreadsBookFinder bookFinder,
    GoodreadsShelfReader shelfReader,
    RatingWriter ratingWriter,
    GenreWriter genreWriter,
    GoodreadsWantToReadSync wantToReadSync,
    WantToReadList wantToReadList,
    ReadingProgressReader progressReader,
    GoodreadsToDoList toDoList,
    IAutoSmartFilterService autoSmartFilterService,
    GoodreadsStateFile stateFile,
    HardcoverStateFile hardcoverStateFile,
    ILogger<GoodreadsSyncService> logger)
    : IGoodreadsSyncService
{
    private const int MaxFailuresInARow = 5;
    private static readonly SemaphoreSlim RunLock = new(1, 1);

    public async Task<GoodreadsSyncDto> GetStatus(CancellationToken ct = default)
    {
        var state = await stateFile.Load(ct);
        var settings = await settingsStore.GetGoodreads(ct);
        var found = state.Lookups.Values.Select(l => l.Book).OfType<FoundBook>().ToList();

        return new GoodreadsSyncDto
        {
            Settings = new GoodreadsSyncSettingsDto(settings.SyncRatings, settings.SyncGenres, settings.SyncWantToRead, settings.SyncProgress),
            IsRunning = RunLock.CurrentCount == 0,
            LastRunUtc = state.LastRunUtc,
            HasFailed = state.HasFailed,
            BookCount = state.BookCount,
            CheckedCount = Math.Min(state.Lookups.Count, state.BookCount),
            FoundCount = Math.Min(found.Count, state.BookCount),
            RatedCount = found.Count(b => b.Rating != null),
            // Some may still be from Hardcover, until Goodreads shows the page of the book
            GenreCount = state.ChapterGenres.Keys.Count(id => state.GetBook(id) is { Genres.Count: > 0 }),
            Shelves = state.Shelves
        };
    }

    [AutomaticRetry(Attempts = 0)]
    public async Task Sync(CancellationToken ct = default)
    {
        if (!await RunLock.WaitAsync(TimeSpan.Zero, ct)) return;

        try
        {
            GoodreadsSettingsDto settings;
            do
            {
                settings = await settingsStore.GetGoodreads(ct);
                await Sync(settings, ct);
            // Turning something on or off during a run starts another one, but that ended right away
            } while (settings != await settingsStore.GetGoodreads(ct));
        }
        finally
        {
            RunLock.Release();
        }
    }

    public async Task<GoodreadsChangesDto> GetChanges(CancellationToken ct = default) => ToDto(await GetToDos(ct), await stateFile.Load(ct));

    public async Task<string> GetImportFile(CancellationToken ct = default)
    {
        return GoodreadsImportFile.Create((await GetChanges(ct)).Changes, DateOnly.FromDateTime(DateTime.Now));
    }

    public async Task<GoodreadsChangesDto> Ignore(IgnoreGoodreadsChangeDto change, CancellationToken ct = default)
    {
        await ChangeState(state => state.Ignored.Add(change), ct);
        return await GetChanges(ct);
    }

    public async Task<GoodreadsChangesDto> StopIgnoring(CancellationToken ct = default)
    {
        await ChangeState(state => state.Ignored.Clear(), ct);
        return await GetChanges(ct);
    }

    private static GoodreadsChangesDto ToDto(List<GoodreadsToDo> toDos, GoodreadsSyncState state)
    {
        var changes = toDos.ConvertAll(t => t.Change);
        var visible = changes.Where(c => !state.Ignored.Contains(new IgnoreGoodreadsChangeDto(c.BookId, c.Kind))).ToList();

        return new GoodreadsChangesDto(visible, changes.Count - visible.Count);
    }

    private async Task<List<GoodreadsToDo>> GetToDos(CancellationToken ct)
    {
        var settings = await settingsStore.GetGoodreads(ct);
        var state = await stateFile.Load(ct);
        if (!HasShelves(settings) || state.LastShelves == null) return [];

        var user = await unitOfWork.UserRepository.GetDefaultAdminUser(ct: ct);
        return await toDoList.Get(user.Id, settings, await libraryBookRepository.GetBooksForUserAsync(user.Id, ct), state, ct);
    }

    private async Task Sync(GoodreadsSettingsDto settings, CancellationToken ct)
    {
        var isOn = settings.SyncRatings || settings.SyncGenres || HasShelves(settings);
        var hasReplacedGenres = (await stateFile.Load(ct)).HasReplacedGenres;

        var user = await unitOfWork.UserRepository.GetDefaultAdminUser(ct: ct);
        var books = await libraryBookRepository.GetBooksForUserAsync(user.Id, ct);
        var booksToFind = isOn ? await GetBooksToFind(user.Id, books, settings, ct) : [];
        await ChangeState(async state =>
        {
            // Right away, or the sync with Hardcover would put the original genres back while this one is looking up books
            await TakeOver(settings, state, ct);
            if (!settings.SyncWantToRead) await wantToReadSync.Forget(ct);
            if (state.LastShelves?.UserId != settings.UserId) state.ForgetShelves();
            state.ForgetAllExcept(books);
            state.BookCount = booksToFind.Count;
            state.HasFailed = false;
        }, ct);
        if (!isOn && !hasReplacedGenres) return;

        var hasFailed = isOn && !await LookUp(booksToFind, settings, ct);
        // That takes a while, so something may have been turned off since, or books removed
        settings = await settingsStore.GetGoodreads(ct);
        books = await libraryBookRepository.GetBooksForUserAsync(user.Id, ct);
        var shelves = HasShelves(settings) ? await ReadShelves(settings.UserId, ct) : null;
        await ChangeState(state => Write(user.Id, books, shelves, settings, state, ct), ct);
        if (HasShelves(settings)) await FindIsbns(books, ct);

        await ChangeState(state =>
        {
            state.HasFailed = hasFailed;
            state.LastRunUtc = DateTime.UtcNow;
            logger.LogInformation("Synced with Goodreads: {BookCount} books to look up, {FoundCount} found", state.BookCount, state.Lookups.Values.Count(l => l.Book != null));
        }, ct);
    }

    /// <summary>
    /// The shelves are about a few books only, so there is no need to ask for the rest
    /// </summary>
    private async Task<IList<LibraryBookDto>> GetBooksToFind(int userId, IList<LibraryBookDto> books, GoodreadsSettingsDto settings, CancellationToken ct)
    {
        if (settings.SyncRatings || settings.SyncGenres) return books;

        var listed = settings.SyncWantToRead ? await wantToReadList.GetSeriesIds(userId, ct) : [];
        var read = settings.SyncProgress ? (await progressReader.Read(userId, ct)).Select(p => p.ChapterId).ToHashSet() : [];

        return books.Where(b => listed.Contains(b.SeriesId) || read.Contains(b.ChapterId)).ToList();
    }

    /// <returns>False when some books are missing, or their genres</returns>
    private async Task<bool> LookUp(IList<LibraryBookDto> books, GoodreadsSettingsDto settings, CancellationToken ct)
    {
        var earlier = await stateFile.Load(ct);
        // Its links may have replaced those to Goodreads, which came with the files
        var hardcover = await hardcoverStateFile.Load(ct);
        var failures = 0;

        foreach (var book in books.Where(b => earlier.NeedsLookup(b, settings.SyncGenres && !bookFinder.HasGivenUpOnPages)))
        {
            // The next run starts right away
            if (settings != await settingsStore.GetGoodreads(ct)) return true;

            try
            {
                var fileId = BookLink.FindGoodreadsId(book.WebLinks) ?? hardcover.Lookups.GetValueOrDefault(book.ChapterId)?.GoodreadsId;
                var goodreadsId = earlier.GetKnownId(book) ?? (int.TryParse(fileId, out var id) ? id : null);
                var found = await bookFinder.Find(book, goodreadsId, settings.SyncGenres, ct);
                await ChangeState(state => state.AddLookupKeepingDetails(book, found), ct);
                failures = 0;
            }
            catch (Exception ex) when (GoodreadsClient.IsFailure(ex))
            {
                failures++;
                logger.LogWarning("Could not look up {Title} on Goodreads, the next run tries again: {Message}", book.Title, ex.Message);
                if (failures < MaxFailuresInARow) continue;

                logger.LogError(ex, "Could not look up books on Goodreads, the next run continues from here: {Message}", ex.Message);
                return false;
            }
        }

        return failures == 0 && !bookFinder.HasGivenUpOnPages;
    }

    /// <returns>Null when they could not be read</returns>
    private async Task<GoodreadsShelves?> ReadShelves(int goodreadsUserId, CancellationToken ct)
    {
        try
        {
            return await shelfReader.Read(goodreadsUserId, ct);
        }
        catch (Exception ex) when (GoodreadsClient.IsFailure(ex))
        {
            logger.LogError(ex, "Could not read the shelves on Goodreads, so Want to Read was not changed: {Message}", ex.Message);
            return null;
        }
    }

    private async Task Write(int userId, IList<LibraryBookDto> books, GoodreadsShelves? shelves, GoodreadsSettingsDto settings, GoodreadsSyncState state, CancellationToken ct)
    {
        await TakeOver(settings, state, ct);
        var hadReplacedGenres = state.HasReplacedGenres;
        var genrePicker = settings.SyncGenres ? new GenrePicker(state.Lookups.Values.Select(l => l.Book).OfType<FoundBook>()) : null;
        foreach (var series in books.GroupBy(b => b.SeriesId).Select(s => s.ToList()))
        {
            if (settings.SyncRatings && await ratingWriter.Write(userId, series, state, ct)) await stateFile.Save(state, ct);
            // Those from Hardcover stay until the ones here are known
            if (settings.SyncGenres ? state.KnowsGenres(series) : hadReplacedGenres) await genreWriter.Write(series[0].SeriesId, genrePicker, state, () => stateFile.Save(state, ct), ct);
        }

        if (settings.SyncGenres || hadReplacedGenres)
        {
            await unitOfWork.GenreRepository.RemoveAllGenreNoLongerAssociated(ct);
            await autoSmartFilterService.RefreshAll(ct);
        }

        if (HasShelves(settings)) state.Shelves = await Follow(userId, books, shelves, settings, state, ct);
    }

    private async Task TakeOver(GoodreadsSettingsDto settings, GoodreadsSyncState state, CancellationToken ct)
    {
        var hardcover = await hardcoverStateFile.Load(ct);
        if (!state.TakeOver(hardcover, settings.SyncRatings, settings.SyncGenres)) return;

        await stateFile.Save(state, ct);
        await hardcoverStateFile.Save(hardcover, ct);
    }

    private async Task<GoodreadsShelvesDto> Follow(int userId, IList<LibraryBookDto> books, GoodreadsShelves? shelves, GoodreadsSettingsDto settings, GoodreadsSyncState state, CancellationToken ct)
    {
        if (shelves == null) return new GoodreadsShelvesDto { RunUtc = DateTime.UtcNow, Result = GoodreadsShelvesResult.Failed };

        if (shelves.Books.Count == 0 && state.LastShelves?.Books.Count > 0)
        {
            logger.LogWarning("Goodreads showed no books at all, so Want to Read was not changed");
            return new GoodreadsShelvesDto { RunUtc = DateTime.UtcNow, Result = GoodreadsShelvesResult.Empty };
        }

        state.LastShelves = shelves;
        var result = shelves.IncompleteShelves.Count == 0 ? GoodreadsShelvesResult.Success : GoodreadsShelvesResult.Incomplete;

        return settings.SyncWantToRead
            ? await wantToReadSync.Sync(userId, shelves, books, state, result, ct)
            : new GoodreadsShelvesDto { RunUtc = DateTime.UtcNow, Result = result };
    }

    /// <summary>
    /// Only the page of a book has the ISBN, which Goodreads needs to import it
    /// </summary>
    private async Task FindIsbns(IList<LibraryBookDto> books, CancellationToken ct)
    {
        foreach (var toDo in (await GetToDos(ct)).Where(t => t.Change is { Isbn: null, BookId: > 0 }))
        {
            var state = await stateFile.Load(ct);
            if (toDo.ChapterId is not { } chapterId || state.GetBook(chapterId) is not { IsPartial: true } found || found.Id != toDo.Change.BookId) continue;

            var page = await bookFinder.TryReadPage(found.Id, ct);
            if (page != null) await ChangeState(s => s.AddLookupKeepingDetails(books.First(b => b.ChapterId == chapterId), page), ct);
        }
    }

    private static bool HasShelves(GoodreadsSettingsDto settings) => settings.UserId > 0 && (settings.SyncWantToRead || settings.SyncProgress);

    private Task ChangeState(Action<GoodreadsSyncState> change, CancellationToken ct)
    {
        return ChangeState(state =>
        {
            change(state);
            return Task.CompletedTask;
        }, ct);
    }

    private async Task ChangeState(Func<GoodreadsSyncState, Task> change, CancellationToken ct)
    {
        await SyncLock.Instance.WaitAsync(ct);
        try
        {
            var state = await stateFile.Load(ct);
            await change(state);
            await stateFile.Save(state, ct);
        }
        finally
        {
            SyncLock.Instance.Release();
        }
    }
}
