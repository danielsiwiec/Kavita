using System;
using System.Collections.Generic;
using System.Linq;
using Kavita.Models.DTOs.Hardcover;

namespace Kavita.Services.BookSync;

/// <summary>
/// A book the user keeps track of on Hardcover or Goodreads
/// </summary>
public sealed record TrackedBook
{
    public const int WantToRead = 1;
    public const int CurrentlyReading = 2;
    public const int Read = 3;

    /// <summary>
    /// Of the entry on the shelf
    /// </summary>
    public required int Id { get; init; }
    public required int BookId { get; init; }
    public required int Status { get; init; }
    public required string Title { get; init; }
    public required List<string> Authors { get; init; }
    /// <summary>
    /// Removing it would lose something the user added there, like a rating or notes
    /// </summary>
    public required bool HasDetails { get; init; }

    /// <param name="tracked"></param>
    /// <param name="library"></param>
    /// <param name="getBookId">The Id of a library book on the other side, null when it is not there</param>
    /// <returns>What the user keeps track of by Chapter Id</returns>
    internal static ILookup<int, TrackedBook> FindInLibrary(IEnumerable<TrackedBook> tracked, IList<LibraryBookDto> library, Func<int, int?> getBookId)
    {
        var byId = library.Where(b => getBookId(b.ChapterId) != null).ToLookup(b => getBookId(b.ChapterId)!.Value, b => b.ChapterId);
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
}
