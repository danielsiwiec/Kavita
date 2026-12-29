using System;
using System.Collections.Generic;
using System.Linq;
using Kavita.Models.DTOs.Hardcover;

namespace Kavita.Services.Hardcover;

/// <summary>
/// What earlier runs found and wrote. Rebuilding it loses the original genres, and which ratings and links are the sync's own
/// </summary>
public sealed record HardcoverSyncState
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    /// <summary>
    /// By Chapter Id
    /// </summary>
    public Dictionary<int, HardcoverLookup> Lookups { get; init; } = [];
    /// <summary>
    /// Written ratings by Series Id
    /// </summary>
    public Dictionary<int, float> SeriesRatings { get; init; } = [];
    /// <summary>
    /// Written ratings by Chapter Id
    /// </summary>
    public Dictionary<int, float> ChapterRatings { get; init; } = [];
    /// <summary>
    /// Written links by Series Id
    /// </summary>
    public Dictionary<int, string> SeriesLinks { get; init; } = [];
    /// <summary>
    /// By Series Id
    /// </summary>
    public Dictionary<int, ReplacedGenres> SeriesGenres { get; init; } = [];
    /// <summary>
    /// By Chapter Id
    /// </summary>
    public Dictionary<int, ReplacedGenres> ChapterGenres { get; init; } = [];
    /// <summary>
    /// How the last sync of Want to Read went
    /// </summary>
    public HardcoverWantToReadDto? WantToRead { get; set; }
    /// <summary>
    /// Percentages Hardcover knows about by Chapter Id, whether it took them or already was further along
    /// </summary>
    public Dictionary<int, float> SentProgress { get; init; } = [];
    /// <summary>
    /// The account on Hardcover <see cref="SentProgress"/> is about
    /// </summary>
    public int ProgressUserId { get; set; }
    /// <summary>
    /// How sending progress went the last time there was something to send
    /// </summary>
    public HardcoverProgressDto? Progress { get; set; }
    /// <summary>
    /// Highlights Hardcover knows about by Annotation Id
    /// </summary>
    public Dictionary<int, SentHighlight> SentHighlights { get; init; } = [];
    /// <summary>
    /// The account on Hardcover <see cref="SentHighlights"/> is about
    /// </summary>
    public int HighlightsUserId { get; set; }
    /// <summary>
    /// How sending highlights went the last time there was something to send
    /// </summary>
    public HardcoverHighlightsDto? Highlights { get; set; }
    public int BookCount { get; set; }
    public DateTime? LastRunUtc { get; set; }
    public bool HasFailed { get; set; }

    public bool HasReplacedGenres => SeriesGenres.Count > 0 || ChapterGenres.Count > 0;

    /// <summary>
    /// A missing link to Goodreads is no reason, as the sync replaces it with one to Hardcover
    /// </summary>
    public bool NeedsLookup(LibraryBookDto book)
    {
        return !IsUnchanged(book) || Lookups[book.ChapterId].CheckedUtc < DateTime.UtcNow - MaxAge;
    }

    /// <returns>The Hardcover Id of an earlier lookup, unless the book was corrected since</returns>
    public int? GetKnownId(LibraryBookDto book) => IsUnchanged(book) ? Lookups[book.ChapterId].Book?.Id : null;

    public HardcoverBook? GetBook(int chapterId) => Lookups.GetValueOrDefault(chapterId)?.Book;

    /// <returns>Null for another highlight that got the same Id, as after restoring a backup of the database</returns>
    public SentHighlight? GetSentHighlight(HighlightDto highlight)
    {
        return SentHighlights.TryGetValue(highlight.Id, out var sent) && sent.ChapterId == highlight.ChapterId ? sent : null;
    }

    public void AddLookup(LibraryBookDto book, HardcoverBook? found)
    {
        // A link to an edition Hardcover does not know is no reason to forget a book that was found without it
        if (found == null && Lookups.TryGetValue(book.ChapterId, out var earlier) && earlier.Metadata == Describe(book)) found = earlier.Book;

        Lookups[book.ChapterId] = new HardcoverLookup(Describe(book), BookLink.FindGoodreadsId(book.WebLinks), DateTime.UtcNow, found);
    }

    public void ForgetAllExcept(IList<LibraryBookDto> books)
    {
        var chapterIds = books.Select(b => b.ChapterId).ToHashSet();
        var seriesIds = books.Select(b => b.SeriesId).ToHashSet();

        KeepOnly(Lookups, chapterIds);
        KeepOnly(ChapterRatings, chapterIds);
        KeepOnly(ChapterGenres, chapterIds);
        KeepOnly(SentProgress, chapterIds);
        KeepOnly(SeriesRatings, seriesIds);
        KeepOnly(SeriesLinks, seriesIds);
        KeepOnly(SeriesGenres, seriesIds);
        ForgetHighlightsExcept(books);
        BookCount = books.Count;
    }

    public void ForgetHighlightsExcept(IList<LibraryBookDto> books)
    {
        var chapterIds = books.Select(b => b.ChapterId).ToHashSet();
        KeepOnly(SentHighlights, SentHighlights.Where(h => chapterIds.Contains(h.Value.ChapterId)).Select(h => h.Key).ToHashSet());
    }

    private bool IsUnchanged(LibraryBookDto book)
    {
        return Lookups.TryGetValue(book.ChapterId, out var lookup)
            && lookup.Metadata == Describe(book)
            && (BookLink.FindGoodreadsId(book.WebLinks) is not { } goodreadsId || goodreadsId == lookup.GoodreadsId);
    }

    private static void KeepOnly<T>(Dictionary<int, T> values, HashSet<int> ids)
    {
        foreach (var id in values.Keys.Where(id => !ids.Contains(id)).ToList())
        {
            values.Remove(id);
        }
    }

    private static string Describe(LibraryBookDto book)
    {
        return string.Join('|', [book.SeriesName, book.Title, book.Isbn, .. book.Authors]);
    }
}

/// <param name="Metadata">What the book was looked up by</param>
/// <param name="GoodreadsId">Like <paramref name="Metadata"/>, null when the book had none</param>
/// <param name="CheckedUtc"></param>
/// <param name="Book">Null when it was not found</param>
public sealed record HardcoverLookup(string Metadata, string? GoodreadsId, DateTime CheckedUtc, HardcoverBook? Book);

/// <param name="Original">What to put back when the sync is turned off</param>
/// <param name="Written">Anything else was changed by the user since</param>
public sealed record ReplacedGenres(List<string> Original, List<string> Written);

/// <param name="ChapterId"></param>
/// <param name="QuoteId">Null when the user wrote the same quote on Hardcover, which is left alone</param>
/// <param name="Hash">Of the text and note Hardcover got</param>
public sealed record SentHighlight(int ChapterId, int? QuoteId, string Hash);
