using System;
using System.Collections.Generic;
using System.Linq;
using Kavita.Models.DTOs.Hardcover;

namespace Kavita.Services.BookSync;

/// <summary>
/// What to change on either side, so that Want to Read is the same in Kavita and on Hardcover or Goodreads
/// </summary>
/// <remarks>
/// Kavita lists series and the other side books. A series belongs on the list while at least one of its books is on the shelf
/// </remarks>
internal sealed record WantToReadPlan
{
    /// <summary>
    /// On both sides once Kavita is changed
    /// </summary>
    public HashSet<ShelvedBookDto> Shared { get; } = [];
    public HashSet<int> SeriesToAdd { get; } = [];
    public HashSet<int> SeriesToRemove { get; } = [];
    public List<ShelvedBookDto> BooksToAdd { get; } = [];
    public List<(ShelvedBookDto Book, TrackedBook Tracked)> BooksToRemove { get; } = [];
    public int MatchCount { get; private set; }

    /// <param name="listed">Series on Want to Read in Kavita</param>
    /// <param name="tracked">All books on the other side, whatever their status</param>
    /// <param name="library"></param>
    /// <param name="shared">What both sides had after the last sync. Empty for the first one, which therefore removes nothing</param>
    /// <param name="getBookId">The Id of a library book on the other side, null when it is not there</param>
    public static WantToReadPlan Create(HashSet<int> listed, List<TrackedBook> tracked, IList<LibraryBookDto> library, IEnumerable<ShelvedBookDto> shared,
        Func<LibraryBookDto, int?> getBookId)
    {
        var plan = new WantToReadPlan();
        var series = library.GroupBy(b => b.SeriesId).ToDictionary(s => s.Key, s => s.ToList());
        var known = shared.Where(b => series.ContainsKey(b.SeriesId)).ToHashSet();
        var shelf = tracked.Where(b => b.Status == TrackedBook.WantToRead).DistinctBy(b => b.BookId).ToDictionary(b => b.BookId);

        var trackedMatches = Match(tracked.DistinctBy(b => b.BookId), library, listed, getBookId);
        var trackedChapters = trackedMatches.Values.Select(b => b.ChapterId).ToHashSet();
        var matches = trackedMatches.Where(m => shelf.ContainsKey(m.Key.BookId)).ToDictionary(m => m.Key, m => (LibraryBookDto?) m.Value);
        plan.MatchCount = matches.Count;
        // A book that is no longer found in the library, like after correcting its title, is still shelved
        foreach (var book in known.Where(b => shelf.ContainsKey(b.BookId)))
        {
            matches.TryAdd(book, null);
        }

        foreach (var (book, libraryBook) in matches)
        {
            var isFinished = libraryBook?.IsFinished ?? series[book.SeriesId].TrueForAll(b => b.IsFinished);
            plan.AddShelved(book, shelf[book.BookId], isFinished, listed.Contains(book.SeriesId), known.Contains(book));
        }

        var shelvedSeries = matches.Keys.Select(b => b.SeriesId).ToHashSet();
        foreach (var seriesId in listed.Where(id => series.ContainsKey(id) && !shelvedSeries.Contains(id)))
        {
            if (known.Any(b => b.SeriesId == seriesId)) plan.SeriesToRemove.Add(seriesId);
            else plan.AddUnshelved(series[seriesId].Where(b => !trackedChapters.Contains(b.ChapterId)), tracked, getBookId);
        }

        return plan;
    }

    private void AddShelved(ShelvedBookDto book, TrackedBook tracked, bool isFinished, bool isListed, bool isKnown)
    {
        if (isListed)
        {
            Shared.Add(book);
            return;
        }

        // Kavita takes finished series off the list by itself
        if (isFinished) return;

        if (!isKnown) SeriesToAdd.Add(book.SeriesId);
        else if (!tracked.HasDetails) BooksToRemove.Add((book, tracked));

        // Also when it stays on the other side for its details, or it would look new there and come back
        Shared.Add(book);
    }

    /// <summary>
    /// Shelves the next book of a series the user put on the list in Kavita. Books the user has read or is reading on the other side are left alone
    /// </summary>
    private void AddUnshelved(IEnumerable<LibraryBookDto> untracked, List<TrackedBook> tracked, Func<LibraryBookDto, int?> getBookId)
    {
        // A second copy of a tracked book has the same Id
        var trackedIds = tracked.Select(b => b.BookId).ToHashSet();
        var next = untracked.FirstOrDefault(b => !b.IsFinished && getBookId(b) is { } id && !trackedIds.Contains(id));
        if (next != null) BooksToAdd.Add(new ShelvedBookDto(next.SeriesId, getBookId(next)!.Value));
    }

    private static Dictionary<ShelvedBookDto, LibraryBookDto> Match(IEnumerable<TrackedBook> tracked, IList<LibraryBookDto> library, HashSet<int> listed,
        Func<LibraryBookDto, int?> getBookId)
    {
        var byId = library.Where(b => getBookId(b) != null).ToLookup(b => getBookId(b)!.Value);
        var matcher = new BookMatcher(library);
        var matches = new Dictionary<ShelvedBookDto, LibraryBookDto>();

        foreach (var book in tracked)
        {
            // Of several copies, the one that is on the list. Hardcover also has duplicates, which only have the title in common
            var match = byId[book.BookId].OrderByDescending(b => listed.Contains(b.SeriesId)).FirstOrDefault() ?? matcher.Match(book.Title, book.Authors);
            if (match != null) matches[new ShelvedBookDto(match.SeriesId, book.BookId)] = match;
        }

        return matches;
    }
}
