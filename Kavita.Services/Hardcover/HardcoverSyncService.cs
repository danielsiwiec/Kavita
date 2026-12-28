using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Hangfire;
using Kavita.API.Database;
using Kavita.API.Repositories;
using Kavita.API.Services;
using Kavita.Models.DTOs.Hardcover;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Hardcover;

public class HardcoverSyncService(
    IUnitOfWork unitOfWork,
    IHardcoverService hardcoverService,
    ILibraryBookRepository libraryBookRepository,
    HardcoverBookFinder bookFinder,
    HardcoverRatingWriter ratingWriter,
    HardcoverGenreWriter genreWriter,
    HardcoverWantToReadSync wantToReadSync,
    HardcoverProgressSync progressSync,
    IAutoSmartFilterService autoSmartFilterService,
    HardcoverStateFile stateFile,
    ILogger<HardcoverSyncService> logger)
    : IHardcoverSyncService
{
    private const int MaxFailuresInARow = 5;
    private static readonly SemaphoreSlim RunLock = new(1, 1);

    public async Task<HardcoverSyncDto> GetStatus(CancellationToken ct = default)
    {
        var state = await stateFile.Load(ct);
        var settings = await hardcoverService.GetSettings(ct);
        var found = state.Lookups.Values.Select(l => l.Book).OfType<HardcoverBook>().ToList();

        return new HardcoverSyncDto
        {
            Settings = new HardcoverSyncSettingsDto(settings.SyncRatings, settings.SyncGenres, settings.SyncWantToRead, settings.SyncProgress),
            IsRunning = RunLock.CurrentCount == 0,
            LastRunUtc = state.LastRunUtc,
            HasFailed = state.HasFailed,
            BookCount = state.BookCount,
            CheckedCount = state.Lookups.Count,
            FoundCount = found.Count,
            RatedCount = found.Count(b => b.Rating != null),
            GenreCount = state.ChapterGenres.Count,
            WantToRead = state.WantToRead,
            Progress = state.Progress
        };
    }

    [AutomaticRetry(Attempts = 0)]
    public async Task Sync(CancellationToken ct = default)
    {
        if (!await RunLock.WaitAsync(TimeSpan.Zero, ct)) return;

        try
        {
            HardcoverSettingsDto settings;
            do
            {
                settings = await hardcoverService.GetSettings(ct);
                await Sync(settings, ct);
            // Turning something on or off during a run starts another one, but that ended right away
            } while (settings != await hardcoverService.GetSettings(ct));
        }
        finally
        {
            RunLock.Release();
        }
    }

    [AutomaticRetry(Attempts = 0)]
    public async Task SyncProgress(CancellationToken ct = default)
    {
        if (!await RunLock.WaitAsync(TimeSpan.Zero, ct)) return;

        HardcoverSettingsDto settings;
        try
        {
            settings = await hardcoverService.GetSettings(ct);
            if (settings.SyncProgress && settings.ApiKey.Length > 0) await SyncProgress(settings.ApiKey, ct);
        }
        finally
        {
            RunLock.Release();
        }

        // Turning something on or off meanwhile started a run, but that ended right away
        if (settings != await hardcoverService.GetSettings(ct)) await Sync(ct);
    }

    private async Task SyncProgress(string apiKey, CancellationToken ct)
    {
        var state = await stateFile.Load(ct);
        var user = await unitOfWork.UserRepository.GetDefaultAdminUser(ct: ct);
        var changes = await progressSync.GetChanges(user.Id, state, ct);
        if (changes.Count == 0) return;

        // A book added today was not looked up yet
        var books = await libraryBookRepository.GetBooksForUserAsync(user.Id, ct);
        var changedChapters = changes.Select(c => c.ChapterId).ToHashSet();
        await LookUp(apiKey, books.Where(b => changedChapters.Contains(b.ChapterId)).ToList(), state, ct);

        await progressSync.Sync(apiKey, changes, books, state, ct);
    }

    private async Task Sync(HardcoverSettingsDto settings, CancellationToken ct)
    {
        if (!settings.SyncWantToRead) await wantToReadSync.Forget(ct);

        var state = await stateFile.Load(ct);
        if (!CanLookUp(settings) && (settings.SyncGenres || !state.HasReplacedGenres)) return;

        var user = await unitOfWork.UserRepository.GetDefaultAdminUser(ct: ct);
        var books = await libraryBookRepository.GetBooksForUserAsync(user.Id, ct);
        state.ForgetAllExcept(books);
        state.HasFailed = false;
        await stateFile.Save(state, ct);

        if (CanLookUp(settings)) state.HasFailed = !await LookUp(settings.ApiKey, books, state, ct);

        // That takes minutes, so something may have been turned off since
        await Write(await hardcoverService.GetSettings(ct), user.Id, books, state, ct);

        state.LastRunUtc = DateTime.UtcNow;
        await stateFile.Save(state, ct);
        logger.LogInformation("Synced with Hardcover: {BookCount} books in the library, {FoundCount} found", books.Count, state.Lookups.Values.Count(l => l.Book != null));
    }

    private async Task Write(HardcoverSettingsDto settings, int userId, IList<LibraryBookDto> books, HardcoverSyncState state, CancellationToken ct)
    {
        var hadReplacedGenres = state.HasReplacedGenres;
        var genrePicker = settings.SyncGenres ? new GenrePicker(state.Lookups.Values.Select(l => l.Book).OfType<HardcoverBook>()) : null;
        foreach (var series in books.GroupBy(b => b.SeriesId).Select(s => s.ToList()))
        {
            if (settings.SyncRatings) await ratingWriter.Write(userId, series, state, ct);
            if (settings.SyncGenres || hadReplacedGenres) await genreWriter.Write(series[0].SeriesId, genrePicker, state, ct);
        }

        if (settings.SyncGenres || hadReplacedGenres)
        {
            await unitOfWork.GenreRepository.RemoveAllGenreNoLongerAssociated(ct);
            await autoSmartFilterService.RefreshAll(ct);
        }

        // Before Want to Read, which a book leaves when the user starts it
        if (settings.SyncProgress && settings.ApiKey.Length > 0)
        {
            await progressSync.Sync(settings.ApiKey, await progressSync.GetChanges(userId, state, ct), books, state, ct);
        }

        if (settings.SyncWantToRead && settings.ApiKey.Length > 0)
        {
            state.WantToRead = await wantToReadSync.Sync(settings.ApiKey, userId, books, state, ct);
        }
    }

    /// <returns>False when it gave up</returns>
    private async Task<bool> LookUp(string apiKey, IList<LibraryBookDto> books, HardcoverSyncState state, CancellationToken ct)
    {
        try
        {
            var uncertain = await LookUpByNumber(apiKey, books.Where(state.NeedsLookup).ToList(), state, ct);
            await LookUpByTitle(apiKey, books.Where(state.NeedsLookup).ToList(), uncertain, state, ct);
            return true;
        }
        catch (Exception ex) when (HardcoverClient.IsFailure(ex))
        {
            logger.LogError(ex, "Could not look up books on Hardcover, the next run continues from here: {Message}", ex.Message);
            return false;
        }
    }

    /// <returns>Found books which may be the wrong ones, by Chapter Id</returns>
    private async Task<Dictionary<int, HardcoverBook>> LookUpByNumber(string apiKey, List<LibraryBookDto> books, HardcoverSyncState state, CancellationToken ct)
    {
        var uncertain = new Dictionary<int, HardcoverBook>();
        foreach (var batch in books.Chunk(HardcoverBookFinder.BatchSize))
        {
            var found = await bookFinder.FindByNumber(apiKey, batch, state.GetKnownId, ct);
            foreach (var book in batch.Where(b => found.ContainsKey(b.ChapterId)))
            {
                if (HardcoverBookFinder.IsCertain(book, found[book.ChapterId])) state.AddLookup(book, found[book.ChapterId]);
                else uncertain[book.ChapterId] = found[book.ChapterId];
            }

            await stateFile.Save(state, ct);
        }

        return uncertain;
    }

    private async Task LookUpByTitle(string apiKey, List<LibraryBookDto> books, Dictionary<int, HardcoverBook> uncertain, HardcoverSyncState state, CancellationToken ct)
    {
        var failures = 0;
        foreach (var book in books)
        {
            if (!CanLookUp(await hardcoverService.GetSettings(ct))) return;

            try
            {
                var found = await bookFinder.FindByTitle(apiKey, book, ct);
                state.AddLookup(book, found ?? uncertain.GetValueOrDefault(book.ChapterId));
                await stateFile.Save(state, ct);
                failures = 0;
            }
            catch (Exception ex) when (HardcoverClient.IsFailure(ex))
            {
                failures++;
                if (failures == MaxFailuresInARow) throw;
                logger.LogWarning("Could not look up {Title} on Hardcover, the next run tries again: {Message}", book.Title, ex.Message);
            }
        }
    }

    private static bool CanLookUp(HardcoverSettingsDto settings)
    {
        return settings.ApiKey.Length > 0 && (settings.SyncRatings || settings.SyncGenres || settings.SyncWantToRead || settings.SyncProgress);
    }
}
