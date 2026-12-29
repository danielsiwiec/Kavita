using System.Collections.Generic;
using Kavita.Models.DTOs.Goodreads;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Services.BookSync;

namespace Kavita.Services.Goodreads;

/// <inheritdoc/>
public sealed record GoodreadsSyncState : BookSyncState
{
    /// <summary>
    /// The shelves when they were last read, so that what is left to do is known without asking Goodreads again. Null when they never were
    /// </summary>
    public GoodreadsShelves? LastShelves { get; set; }
    /// <summary>
    /// How that went
    /// </summary>
    public GoodreadsShelvesDto? Shelves { get; set; }
    /// <summary>
    /// Changes the user does not want to make on Goodreads
    /// </summary>
    public HashSet<IgnoreGoodreadsChangeDto> Ignored { get; init; } = [];

    public override string? GetLink(int chapterId) => GetBook(chapterId) is { } book ? BookLink.GoodreadsUrl + book.Slug : null;

    protected override bool IsOwnLink(string goodreadsId, BookLookup lookup) => goodreadsId == lookup.Book?.Id.ToString();

    public void ForgetShelves()
    {
        LastShelves = null;
        Shelves = null;
        Ignored.Clear();
    }

    /// <param name="book"></param>
    /// <param name="withPage">What the search knows is not enough</param>
    public bool NeedsLookup(LibraryBookDto book, bool withPage)
    {
        return NeedsLookup(book) || (withPage && GetBook(book.ChapterId) is { IsPartial: true });
    }

    /// <summary>
    /// Whether the page of every book was read, now or earlier. Without it, nothing is known about genres
    /// </summary>
    public bool KnowsGenres(List<LibraryBookDto> series)
    {
        return series.TrueForAll(b => Lookups.TryGetValue(b.ChapterId, out var lookup) && lookup.Book is not { IsPartial: true, Genres.Count: 0 });
    }

    /// <summary>
    /// When Goodreads does not show the page this time, the genres and ISBN from the last time are kept
    /// </summary>
    public void AddLookupKeepingDetails(LibraryBookDto book, FoundBook? found)
    {
        if (found is { IsPartial: true } && GetBook(book.ChapterId) is { } earlier && earlier.Id == found.Id)
        {
            found = found with { Genres = earlier.Genres, Isbn = earlier.Isbn };
        }

        AddLookup(book, found);
    }
}
