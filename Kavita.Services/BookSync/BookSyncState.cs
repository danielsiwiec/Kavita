using System;
using System.Collections.Generic;
using System.Linq;
using Kavita.Models.DTOs.Hardcover;

namespace Kavita.Services.BookSync;

/// <summary>
/// What earlier runs found and wrote. Rebuilding it loses the original genres, and which ratings and links are the sync's own
/// </summary>
public abstract record BookSyncState
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    /// <summary>
    /// By Chapter Id
    /// </summary>
    public Dictionary<int, BookLookup> Lookups { get; init; } = [];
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
    public int BookCount { get; set; }
    public DateTime? LastRunUtc { get; set; }
    public bool HasFailed { get; set; }

    public bool HasReplacedGenres => SeriesGenres.Count > 0 || ChapterGenres.Count > 0;

    /// <returns>The page of the book, null when it was not found</returns>
    public abstract string? GetLink(int chapterId);

    /// <summary>
    /// A missing link to Goodreads is no reason, as the sync may have replaced it with its own
    /// </summary>
    public bool NeedsLookup(LibraryBookDto book)
    {
        return !IsUnchanged(book) || Lookups[book.ChapterId].CheckedUtc < DateTime.UtcNow - MaxAge;
    }

    /// <returns>The Id of an earlier lookup, unless the book was corrected since</returns>
    public int? GetKnownId(LibraryBookDto book) => IsUnchanged(book) ? Lookups[book.ChapterId].Book?.Id : null;

    public FoundBook? GetBook(int chapterId) => Lookups.GetValueOrDefault(chapterId)?.Book;

    public void AddLookup(LibraryBookDto book, FoundBook? found)
    {
        // A link to an edition nobody knows is no reason to forget a book that was found without it
        if (found == null && Lookups.TryGetValue(book.ChapterId, out var earlier) && earlier.Metadata == Describe(book)) found = earlier.Book;

        Lookups[book.ChapterId] = new BookLookup(Describe(book), BookLink.FindGoodreadsId(book.WebLinks), DateTime.UtcNow, found);
    }

    public virtual void ForgetAllExcept(IList<LibraryBookDto> books)
    {
        var chapterIds = books.Select(b => b.ChapterId).ToHashSet();
        var seriesIds = books.Select(b => b.SeriesId).ToHashSet();

        KeepOnly(Lookups, chapterIds);
        KeepOnly(ChapterRatings, chapterIds);
        KeepOnly(ChapterGenres, chapterIds);
        KeepOnly(SeriesRatings, seriesIds);
        KeepOnly(SeriesLinks, seriesIds);
        KeepOnly(SeriesGenres, seriesIds);
        BookCount = books.Count;
    }

    /// <summary>
    /// Makes what another sync wrote this one's own. Otherwise it would look like the user's, and be kept
    /// </summary>
    /// <returns>Whether there was anything, so that both have to be saved</returns>
    public bool TakeOver(BookSyncState other, bool ratings, bool genres)
    {
        var hasMoved = false;
        if (ratings)
        {
            hasMoved |= Move(other.ChapterRatings, ChapterRatings);
            hasMoved |= Move(other.SeriesRatings, SeriesRatings);
            hasMoved |= Move(other.SeriesLinks, SeriesLinks);
        }

        if (genres)
        {
            hasMoved |= Move(other.ChapterGenres, ChapterGenres);
            hasMoved |= Move(other.SeriesGenres, SeriesGenres);
        }

        return hasMoved;
    }

    protected static void KeepOnly<T>(Dictionary<int, T> values, HashSet<int> ids)
    {
        foreach (var id in values.Keys.Where(id => !ids.Contains(id)).ToList())
        {
            values.Remove(id);
        }
    }

    private static bool Move<T>(Dictionary<int, T> from, Dictionary<int, T> to)
    {
        var hasAny = from.Count > 0;
        foreach (var (id, value) in from)
        {
            to[id] = value;
        }

        from.Clear();
        return hasAny;
    }

    private bool IsUnchanged(LibraryBookDto book)
    {
        return Lookups.TryGetValue(book.ChapterId, out var lookup)
            && lookup.Metadata == Describe(book)
            && (BookLink.FindGoodreadsId(book.WebLinks) is not { } goodreadsId || goodreadsId == lookup.GoodreadsId || IsOwnLink(goodreadsId, lookup));
    }

    /// <summary>
    /// The link to Goodreads was written by the sync, so it says nothing new about the book
    /// </summary>
    protected virtual bool IsOwnLink(string goodreadsId, BookLookup lookup) => false;

    private static string Describe(LibraryBookDto book)
    {
        return string.Join('|', [book.SeriesName, book.Title, book.Isbn, .. book.Authors]);
    }
}

/// <param name="Metadata">What the book was looked up by</param>
/// <param name="GoodreadsId">Like <paramref name="Metadata"/>, null when the book had none</param>
/// <param name="CheckedUtc"></param>
/// <param name="Book">Null when it was not found</param>
public sealed record BookLookup(string Metadata, string? GoodreadsId, DateTime CheckedUtc, FoundBook? Book);

/// <param name="Original">What to put back when the sync is turned off</param>
/// <param name="Written">Anything else was changed by the user since</param>
public sealed record ReplacedGenres(List<string> Original, List<string> Written);
