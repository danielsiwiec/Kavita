using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Repositories;
using Kavita.API.Services.Reading;
using Kavita.Models.DTOs.Hardcover;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Hardcover;

/// <summary>
/// Tells Hardcover which books the user is reading, how far they are, and which they finished. Never changes anything in Kavita
/// </summary>
public sealed class HardcoverProgressSync(
    ILibraryBookRepository repository,
    IBookProgressService bookProgressService,
    HardcoverShelf shelf,
    HardcoverStateFile stateFile,
    ILogger<HardcoverProgressSync> logger)
{
    /// <summary>
    /// Having a look at a book does not mean reading it
    /// </summary>
    private const float MinPercentage = 1;
    private const float Finished = 100;
    private const int MaxFailures = 3;

    private enum Change { None, Started, Updated, Finished }

    /// <returns>Books with another progress than Hardcover was told</returns>
    public async Task<List<ReadingProgress>> GetChanges(int userId, HardcoverSyncState state, CancellationToken ct)
    {
        var percentages = (await bookProgressService.GetInProgress(userId, ct))
            .DistinctBy(p => p.ChapterId)
            .ToDictionary(p => p.ChapterId, p => p.Percentage);

        return (await repository.GetReadBooksAsync(userId, ct))
            .Select(b => ToProgress(b, percentages.TryGetValue(b.ChapterId, out var percentage) ? percentage : b.PagesRead / (float) b.Pages))
            .Where(b => b.Percentage >= MinPercentage)
            .Where(b => !state.SentProgress.TryGetValue(b.ChapterId, out var sent) || !sent.Equals(b.Percentage))
            .ToList();
    }

    /// <summary>
    /// Remembers every book right away. What fails is tried again by the next run
    /// </summary>
    public async Task Sync(string apiKey, List<ReadingProgress> changes, IList<LibraryBookDto> library, HardcoverSyncState state, CancellationToken ct)
    {
        // Books that are not on Hardcover, like magazines
        if (!changes.Exists(c => state.GetBook(c.ChapterId) != null)) return;

        var result = await Send(apiKey, changes, library, state, ct);
        var isNews = result.Result != HardcoverShelfResult.Success || result.StartedCount + result.UpdatedCount + result.FinishedCount > 0;
        if (isNews || state.Progress?.Result != HardcoverShelfResult.Success) state.Progress = result;
        await stateFile.Save(state, ct);
    }

    private async Task<HardcoverProgressDto> Send(string apiKey, List<ReadingProgress> changes, IList<LibraryBookDto> library, HardcoverSyncState state,
        CancellationToken ct)
    {
        TrackedBooks tracked;
        try
        {
            tracked = await shelf.Read(apiKey, ct);
        }
        catch (Exception ex) when (HardcoverClient.IsFailure(ex))
        {
            logger.LogError(ex, "Could not read the shelf on Hardcover, so no progress was sent: {Message}", ex.Message);
            return new HardcoverProgressDto { RunUtc = DateTime.UtcNow, Result = await HardcoverShelf.GetResult(ex) };
        }

        if (state.ProgressUserId != tracked.UserId)
        {
            state.SentProgress.Clear();
            state.ProgressUserId = tracked.UserId;
        }

        if (tracked.Books.Count == 0 && state.SentProgress.Count > 0)
        {
            logger.LogWarning("Hardcover showed no books at all, so no progress was sent");
            return new HardcoverProgressDto { RunUtc = DateTime.UtcNow, Result = HardcoverShelfResult.EmptyLibrary };
        }

        return await Send(apiKey, changes, FindEntries(tracked.Books, library, state), state, ct);
    }

    private async Task<HardcoverProgressDto> Send(string apiKey, List<ReadingProgress> changes, ILookup<int, TrackedBook> entries, HardcoverSyncState state,
        CancellationToken ct)
    {
        var done = new List<Change>();
        var failures = new List<Exception>();
        // The library can have several copies of a book
        foreach (var copies in changes.Where(c => state.GetBook(c.ChapterId) != null).GroupBy(c => state.GetBook(c.ChapterId)!.Id))
        {
            var progress = copies.MaxBy(c => c.Percentage)!;
            // Hardcover has duplicates, so one entry can say that the book was read, while another one still wants it
            var entry = copies.SelectMany(c => entries[c.ChapterId])
                .OrderByDescending(e => e.Status == TrackedBook.Read)
                .ThenByDescending(e => e.Status == TrackedBook.CurrentlyReading)
                .FirstOrDefault();
            var hasReadOn = state.SentProgress.TryGetValue(progress.ChapterId, out var sent) && progress.Percentage > sent;

            try
            {
                done.Add(entry == null ? await Add(apiKey, copies.Key, progress, ct) : await Update(apiKey, entry.Id, progress, hasReadOn, ct));
                foreach (var copy in copies)
                {
                    state.SentProgress[copy.ChapterId] = copy.Percentage;
                }
                await stateFile.Save(state, ct);
            }
            catch (Exception ex) when (HardcoverClient.IsFailure(ex))
            {
                logger.LogError(ex, "Could not send the progress of book {BookId} to Hardcover, the next run tries again: {Message}", copies.Key, ex.Message);
                failures.Add(ex);
                if (failures.Count == MaxFailures) break;
            }
        }

        var result = new HardcoverProgressDto
        {
            RunUtc = DateTime.UtcNow,
            Result = failures.Count == 0 ? HardcoverShelfResult.Success : await HardcoverShelf.GetResult(failures[0]),
            StartedCount = done.Count(c => c == Change.Started),
            UpdatedCount = done.Count(c => c == Change.Updated),
            FinishedCount = done.Count(c => c == Change.Finished)
        };
        logger.LogInformation("Sent reading progress to Hardcover: {StartedCount} books started, {UpdatedCount} further along, {FinishedCount} finished",
            result.StartedCount, result.UpdatedCount, result.FinishedCount);

        return result;
    }

    private async Task<Change> Add(string apiKey, int bookId, ReadingProgress progress, CancellationToken ct)
    {
        var id = await shelf.Add(apiKey, bookId, GetStatus(progress), ct);
        await SaveRead(apiKey, await shelf.ReadEntry(apiKey, id, ct), [], progress, ct);

        return progress.IsFinished ? Change.Finished : Change.Started;
    }

    private async Task<Change> Update(string apiKey, int entryId, ReadingProgress progress, bool hasReadOn, CancellationToken ct)
    {
        var entry = await shelf.ReadEntry(apiKey, entryId, ct);
        var isUndecided = entry.Status is TrackedBook.WantToRead or TrackedBook.CurrentlyReading;
        // Reading it again, or having a look at it, does not undo that it was read. Paused or given up only ends by reading on
        if (entry.Status == TrackedBook.Read || (!isUndecided && !hasReadOn)) return Change.None;

        if (entry.Status == GetStatus(progress)) return await SaveRead(apiKey, entry, entry.Reads, progress, ct) ? Change.Updated : Change.None;

        await shelf.SetStatus(apiKey, entryId, GetStatus(progress), ct);
        // Hardcover may add or finish a read by itself
        await SaveRead(apiKey, await shelf.ReadEntry(apiKey, entryId, ct), entry.Reads, progress, ct);

        return progress.IsFinished ? Change.Finished : Change.Started;
    }

    /// <param name="apiKey"></param>
    /// <param name="entry"></param>
    /// <param name="earlier">The reads of the entry before it was changed. Finished ones are another time the user read the book</param>
    /// <param name="progress"></param>
    /// <param name="ct"></param>
    /// <returns>False when there was nothing to change</returns>
    private async Task<bool> SaveRead(string apiKey, ShelfEntry entry, List<ShelfRead> earlier, ReadingProgress progress, CancellationToken ct)
    {
        var read = entry.Reads.LastOrDefault(r => !earlier.Exists(e => e.Id == r.Id && e.FinishedOn != null));
        if (read != null && !progress.IsFinished && read.Percentage >= progress.Percentage) return false;
        // Marked as read, so nobody knows when it was read. Hardcover takes today, which has to go again
        if (progress is { IsFinished: true, FinishedOn: null } && read?.FinishedOn == null) return false;

        var isNew = read == null || !earlier.Exists(e => e.Id == read.Id);
        read ??= new ShelfRead { Percentage = 0, EditionId = entry.EditionId, Pages = entry.Pages };
        await shelf.SaveRead(apiKey, entry, read with
        {
            // The user may have started one that was there before somewhere else
            StartedOn = isNew ? progress.StartedOn : read.StartedOn,
            FinishedOn = progress.FinishedOn,
            Percentage = progress.Percentage
        }, ct);

        return true;
    }

    /// <returns>Entries on the shelf by Chapter Id</returns>
    private static ILookup<int, TrackedBook> FindEntries(List<TrackedBook> tracked, IList<LibraryBookDto> library, HardcoverSyncState state)
    {
        var byId = library.Where(b => state.GetBook(b.ChapterId) != null).ToLookup(b => state.GetBook(b.ChapterId)!.Id, b => b.ChapterId);
        var matcher = new BookMatcher(library);

        return tracked
            .SelectMany(entry =>
            {
                if (byId.Contains(entry.BookId)) return byId[entry.BookId].Select(chapterId => (chapterId, entry));

                var match = matcher.Match(entry.Title, entry.Authors);
                return match != null ? [(match.ChapterId, entry)] : Enumerable.Empty<(int, TrackedBook)>();
            })
            .ToLookup(e => e.Item1, e => e.Item2);
    }

    private static int GetStatus(ReadingProgress progress) => progress.IsFinished ? TrackedBook.Read : TrackedBook.CurrentlyReading;

    private static ReadingProgress ToProgress(ReadBookDto book, float share)
    {
        if (book.PagesRead < book.Pages)
        {
            return new ReadingProgress(book.ChapterId, Math.Min(MathF.Round(share * Finished, 1), Finished - 0.1f), DateOnly.FromDateTime(book.Started), null);
        }

        // Without a day it was finished, the first one is when it was marked as read
        return book.Finished is { } finished
            ? new ReadingProgress(book.ChapterId, Finished, DateOnly.FromDateTime(book.Started), DateOnly.FromDateTime(finished))
            : new ReadingProgress(book.ChapterId, Finished, null, null);
    }
}

/// <param name="ChapterId"></param>
/// <param name="Percentage">From 0 to 100, which only a finished book has</param>
/// <param name="StartedOn"></param>
/// <param name="FinishedOn">Null when the book is not finished, or was only marked as read</param>
public sealed record ReadingProgress(int ChapterId, float Percentage, DateOnly? StartedOn, DateOnly? FinishedOn)
{
    public bool IsFinished => Percentage >= 100;
}
