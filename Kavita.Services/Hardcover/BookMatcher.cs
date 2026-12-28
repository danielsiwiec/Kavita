using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Kavita.Models.DTOs.Hardcover;

namespace Kavita.Services.Hardcover;

/// <summary>
/// Finds the library book with a title and author from somewhere else.
/// </summary>
/// <remarks>
/// Both are written in many ways, so they are compared from strict to lenient, and the first rule which finds a book wins.
/// The lenient ones give up when several books fit.
/// </remarks>
public sealed partial class BookMatcher
{
    private sealed record Candidate(LibraryBookDto Book, BookTitle Title, List<BookAuthor> Authors, bool IsOnlyBook);

    private readonly List<Candidate> _candidates;

    public BookMatcher(IEnumerable<LibraryBookDto> books)
    {
        _candidates = books
            .GroupBy(b => b.SeriesId)
            .SelectMany(series =>
            {
                var isOnlyBook = series.Count() == 1;
                return series.SelectMany(book => CreateCandidates(book, isOnlyBook));
            })
            .ToList();
    }

    /// <param name="title"></param>
    /// <param name="authors">One of them is enough</param>
    public LibraryBookDto? Match(string title, IEnumerable<string> authors)
    {
        var bookTitle = new BookTitle(title);

        return authors
            .Select(BookAuthor.Parse)
            .DefaultIfEmpty()
            .Select(author => Match(bookTitle, author)?.Book)
            .FirstOrDefault(book => book != null);
    }

    private Candidate? Match(BookTitle title, BookAuthor? author)
    {
        if (title.Full.Length == 0) return null;

        var sameAuthor = author == null ? [] : _candidates.Where(c => c.Authors.Exists(author.IsSamePerson)).ToList();

        // "The Hunger Games" is the first book of the series, not "The Hunger Games: Catching Fire"
        var sameBook = sameAuthor.Where(c => title.HasSubtitle || !c.Title.StartsWithSeries(c.Book.SeriesName)).ToList();

        return sameAuthor.Find(c => c.Title.Full == title.Full)
            ?? FindOnly(sameBook, c => c.Title.HasSameMainTitle(title))
            ?? FindOnly(sameAuthor, c => c.Title.IsNamedPart(title))
            ?? FindOnly(sameBook, c => c.Title.IsNearlyEqual(title))
            // Magazines have no author either, but come with several issues to a series
            ?? _candidates.Find(c => c.Authors.Count == 0 && c.IsOnlyBook && c.Title.Full == title.Full);
    }

    /// <summary>
    /// Several copies of the same book are fine, several books are not
    /// </summary>
    private static Candidate? FindOnly(List<Candidate> candidates, Func<Candidate, bool> isMatch)
    {
        var matches = candidates.Where(isMatch).ToList();
        return matches.TrueForAll(m => m.Title.HasSameMainTitle(matches[0].Title)) ? matches.FirstOrDefault() : null;
    }

    private static IEnumerable<Candidate> CreateCandidates(LibraryBookDto book, bool isOnlyBook)
    {
        // The name of a series is only a stand-in for a missing title. "The Hunger Games" may hold nothing but a later book
        var title = (string.IsNullOrWhiteSpace(book.Title) && isOnlyBook ? book.SeriesName : book.Title) ?? string.Empty;
        var authors = BookAuthor.ParseAll(book.Authors);

        yield return new Candidate(book, new BookTitle(title), authors, isOnlyBook);
        if (authors.Count > 0) yield break;

        // Files without metadata are often called "Author - Title" or "Title - Author"
        var parts = DashRegex().Split(title);
        if (parts.Length != 2) yield break;

        yield return new Candidate(book, new BookTitle(parts[0]), BookAuthor.ParseAll([parts[1]]), isOnlyBook);
        yield return new Candidate(book, new BookTitle(parts[1]), BookAuthor.ParseAll([parts[0]]), isOnlyBook);
    }

    [GeneratedRegex(@"\s+[-–—]\s+")]
    private static partial Regex DashRegex();
}
