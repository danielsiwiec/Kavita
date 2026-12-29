using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.API.Repositories;
using Kavita.API.Services;
using Kavita.API.Services.Reading;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Models.DTOs.Progress;
using Kavita.Services.BookSync;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Hardcover;

/// <summary>
/// Adds what the user highlights to the reading journal on Hardcover, as quotes only the user can see. Never changes anything in Kavita
/// </summary>
public sealed class HardcoverHighlightSync(
    IUnitOfWork unitOfWork,
    ILibraryBookRepository repository,
    IBookProgressService bookProgressService,
    IHardcoverService hardcoverService,
    HardcoverJournal journal,
    HardcoverStateFile stateFile,
    ILogger<HardcoverHighlightSync> logger)
{
    private const int MaxFailures = 3;

    private enum Change { None, Added, Updated, Removed }

    public async Task<HighlightChanges> GetChanges(int userId, HardcoverSyncState state, CancellationToken ct)
    {
        var highlights = await repository.GetHighlightsAsync(userId, ct);
        var ids = highlights.Select(h => h.Id).ToHashSet();

        return new HighlightChanges(
            highlights.Where(h => state.GetSentHighlight(h)?.Hash != GetHash(h)).ToList(),
            state.SentHighlights.Keys.Where(id => !ids.Contains(id)).ToList());
    }

    /// <summary>
    /// Remembers every highlight right away. What fails is tried again by the next run
    /// </summary>
    public async Task Sync(string apiKey, int userId, HighlightChanges changes, IList<LibraryBookDto> library, HardcoverSyncState state, CancellationToken ct)
    {
        // Losing the book, and with it the highlights, is no reason to lose the quotes
        state.ForgetHighlightsExcept(library);

        // The others are in books that are not on Hardcover
        var changed = changes.Changed.Where(h => state.GetBook(h.ChapterId) != null).ToList();
        var removed = changes.Removed.Where(state.SentHighlights.ContainsKey).ToList();
        if (changed.Count > 0 || removed.Count > 0)
        {
            var result = await Send(apiKey, userId, changed, removed, state, ct);
            var isNews = result.Result != HardcoverShelfResult.Success || result.AddedCount + result.UpdatedCount + result.RemovedCount > 0;
            if (isNews || state.Highlights?.Result != HardcoverShelfResult.Success) state.Highlights = result;
        }

        await stateFile.Save(state, ct);
    }

    private async Task<HardcoverHighlightsDto> Send(string apiKey, int userId, List<HighlightDto> changed, List<int> removed, HardcoverSyncState state,
        CancellationToken ct)
    {
        JournalBooks books;
        List<JournalQuote> quotes;
        try
        {
            books = await journal.ReadBooks(apiKey, changed.Select(h => state.GetBook(h.ChapterId)!.Id).Distinct(), ct);
            quotes = await journal.ReadQuotes(apiKey, books.UserId, ct);
        }
        catch (Exception ex) when (HardcoverClient.IsFailure(ex))
        {
            logger.LogError(ex, "Could not read the journal on Hardcover, so no highlights were sent: {Message}", ex.Message);
            return new HardcoverHighlightsDto { RunUtc = DateTime.UtcNow, Result = await HardcoverShelf.GetResult(ex) };
        }

        if (state.HighlightsUserId != books.UserId)
        {
            state.SentHighlights.Clear();
            state.HighlightsUserId = books.UserId;
        }

        var steps = removed.Select(id => (Func<Task<Change>>) (() => Remove(apiKey, id, quotes, state, ct)))
            .Concat(changed.Select(h => (Func<Task<Change>>) (() => Save(apiKey, userId, h, books, quotes, state, ct))));

        return await Run(steps, apiKey, state, ct);
    }

    private async Task<HardcoverHighlightsDto> Run(IEnumerable<Func<Task<Change>>> steps, string apiKey, HardcoverSyncState state, CancellationToken ct)
    {
        var done = new List<Change>();
        var failures = new List<Exception>();
        foreach (var step in steps)
        {
            // The first run takes minutes, so it may have been turned off since
            if (!IsOn(await hardcoverService.GetSettings(ct), apiKey)) break;

            try
            {
                done.Add(await step());
                await stateFile.Save(state, ct);
            }
            catch (Exception ex) when (HardcoverClient.IsFailure(ex))
            {
                logger.LogError(ex, "Could not send a highlight to Hardcover, the next run tries again: {Message}", ex.Message);
                failures.Add(ex);
                if (failures.Count == MaxFailures) break;
            }
        }

        var result = new HardcoverHighlightsDto
        {
            RunUtc = DateTime.UtcNow,
            Result = failures.Count == 0 ? HardcoverShelfResult.Success : await HardcoverShelf.GetResult(failures[0]),
            AddedCount = done.Count(c => c == Change.Added),
            UpdatedCount = done.Count(c => c == Change.Updated),
            RemovedCount = done.Count(c => c == Change.Removed)
        };
        logger.LogInformation("Sent highlights to Hardcover: {AddedCount} added, {UpdatedCount} changed, {RemovedCount} removed",
            result.AddedCount, result.UpdatedCount, result.RemovedCount);

        return result;
    }

    private async Task<Change> Save(string apiKey, int userId, HighlightDto highlight, JournalBooks books, List<JournalQuote> quotes, HardcoverSyncState state,
        CancellationToken ct)
    {
        var entry = GetEntry(highlight);
        if (state.GetSentHighlight(highlight) is { } sent)
        {
            // Otherwise the user removed the quote on Hardcover, or wrote it there
            var canUpdate = quotes.Exists(q => q.Id == sent.QuoteId);
            if (canUpdate) await journal.Update(apiKey, sent.QuoteId!.Value, entry, ct);
            state.SentHighlights[highlight.Id] = sent with { Hash = GetHash(highlight) };

            return canUpdate ? Change.Updated : Change.None;
        }

        var bookId = state.GetBook(highlight.ChapterId)!.Id;
        var known = state.SentHighlights.Values.Select(h => h.QuoteId).ToHashSet();
        // Hardcover may have added it although its answer got lost, and the state file can get lost as well
        var existing = quotes.Find(q => q.BookId == bookId && !known.Contains(q.Id) && IsSame(q.Entry, entry));
        var quoteId = existing switch
        {
            null => await journal.Add(apiKey, new NewQuote
            {
                BookId = bookId,
                Book = books.ById.GetValueOrDefault(bookId),
                Entry = entry,
                Day = DateOnly.FromDateTime(highlight.Created),
                Percentage = await GetPercentage(highlight, userId, ct)
            }, ct),
            { IsFromKavita: true } => existing.Id,
            _ => (int?) null
        };
        state.SentHighlights[highlight.Id] = new SentHighlight(highlight.ChapterId, quoteId, GetHash(highlight));

        return existing == null ? Change.Added : Change.None;
    }

    private async Task<Change> Remove(string apiKey, int highlightId, List<JournalQuote> quotes, HardcoverSyncState state, CancellationToken ct)
    {
        // Another account can have been cleared from the state meanwhile
        var quoteId = state.SentHighlights.GetValueOrDefault(highlightId)?.QuoteId;
        var canRemove = quoteId != null && quotes.Exists(q => q.Id == quoteId);
        if (canRemove) await journal.Remove(apiKey, quoteId!.Value, ct);
        state.SentHighlights.Remove(highlightId);

        return canRemove ? Change.Removed : Change.None;
    }

    private async Task<float?> GetPercentage(HighlightDto highlight, int userId, CancellationToken ct)
    {
        var file = await unitOfWork.DataContext.MangaFile
            .AsNoTracking()
            .Where(f => f.ChapterId == highlight.ChapterId)
            .OrderBy(f => f.Id)
            .FirstOrDefaultAsync(ct);
        if (file == null) return null;

        var position = new ProgressDto
        {
            VolumeId = 0, SeriesId = 0, LibraryId = 0,
            ChapterId = highlight.ChapterId, PageNum = highlight.PageNumber, BookScrollId = highlight.XPath
        };

        return await bookProgressService.GetPercentage(position, userId, file, ct) is { } share ? MathF.Round(share * 100, 1) : null;
    }

    private static bool IsOn(HardcoverSettingsDto settings, string apiKey) => settings.SyncHighlights && settings.ApiKey == apiKey;

    /// <summary>
    /// A quote has a single text, so the note goes below it
    /// </summary>
    private static string GetEntry(HighlightDto highlight)
    {
        var text = highlight.Text.Trim();
        return string.IsNullOrWhiteSpace(highlight.Comment) ? text : $"{text}\n\nNote: {highlight.Comment.Trim()}";
    }

    private static string GetHash(HighlightDto highlight) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(GetEntry(highlight))))[..16];

    private static bool IsSame(string entry, string other) => entry.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries)
        .SequenceEqual(other.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));
}

/// <param name="Changed">Also new ones</param>
/// <param name="Removed">Annotation Ids</param>
public sealed record HighlightChanges(List<HighlightDto> Changed, List<int> Removed)
{
    public static readonly HighlightChanges None = new([], []);

    public bool IsEmpty => Changed.Count == 0 && Removed.Count == 0;
}
