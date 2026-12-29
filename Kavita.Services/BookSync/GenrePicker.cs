using System;
using System.Collections.Generic;
using System.Linq;
using Kavita.Common.Extensions;

namespace Kavita.Services.BookSync;

/// <summary>
/// Picks the genres of library books from what readers call them on Hardcover or Goodreads
/// </summary>
/// <remarks>
/// Readers type genres freely. A library of 650 books had 621 of them, such as "Sci-fi", "Fiction:Suspense" and "grisham". There is no list of
/// good ones here, so that this works for any book: a genre counts when several readers, or several books of the library, agree on it.
/// </remarks>
public sealed class GenrePicker
{
    private const int MaxGenres = 3;
    /// <summary>
    /// Compared to the genre most readers picked. A few find some fantasy in almost any novel
    /// </summary>
    private const double MinShareOfVotes = 0.25;
    /// <summary>
    /// How many books of the library make up for a genre that only one reader picked
    /// </summary>
    private const double MinShareOfBooks = 0.01;

    /// <summary>
    /// "Fiction:Suspense" and "Thriller &amp; Suspense" agree on one genre
    /// </summary>
    private static readonly char[] Separators = [';', ':', '|', '>', '/', ',', '&'];
    private static readonly HashSet<string> SaysNothing = ["fiction", "nonfiction", "general", "english", "audiobook", "ebook", "novel", "adult", "bookclub"];
    private static readonly Dictionary<string, string> OtherSpellings = new() { ["scifi"] = "sciencefiction", ["humour"] = "humor" };

    private readonly Dictionary<string, int> _bookCounts;
    private readonly Dictionary<string, string> _names;
    /// <summary>
    /// On Goodreads, "Science Fiction Fantasy" is either of them. Next to one of the two it adds nothing
    /// </summary>
    private readonly Dictionary<string, string[]> _combinations;
    private readonly double _minBooks;

    /// <param name="library">All books that were found</param>
    public GenrePicker(IEnumerable<FoundBook> library)
    {
        // The same book may be there twice, looked up on different days
        var books = library
            .GroupBy(b => b.Id, b => b.Genres.SelectMany(g => Split(g.Name)))
            .Select(b => b.SelectMany(g => g).ToList())
            .Where(b => b.Count > 0)
            .ToList();

        _minBooks = Math.Max(2, books.Count * MinShareOfBooks);
        _bookCounts = books.SelectMany(b => b.Select(g => g.Key).Distinct()).CountBy(k => k).ToDictionary();
        _combinations = _bookCounts.Keys
            .Select(k => (Key: k, Parts: FindParts(k)))
            .Where(c => c.Parts != null)
            .ToDictionary(c => c.Key, c => c.Parts!);
        _names = books.SelectMany(b => b).GroupBy(g => g.Key, g => g.Name).ToDictionary(g => g.Key, GetUsualSpelling);
    }

    /// <param name="books">The genres of every book in a series, or of a single one. They have to be in the library</param>
    /// <returns>The genres most readers agree on, the most common first</returns>
    public List<string> Pick(IEnumerable<IEnumerable<FoundGenre>> books)
    {
        var shares = books.Select(GetShares).Where(s => s.Count > 0).ToList();
        var genres = shares
            .SelectMany(s => s)
            .GroupBy(s => s.Key, s => s.Value / shares.Count)
            .Select(g => (g.Key, Share: Math.Round(g.Sum(), 6)))
            .OrderByDescending(g => g.Share)
            .ThenByDescending(g => _bookCounts[g.Key])
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .ToList();

        return genres.Take(MaxGenres).Where(g => g.Share >= genres[0].Share * MinShareOfVotes).Select(g => _names[g.Key]).ToList();
    }

    /// <summary>
    /// The share of each genre in the votes, so that books with many votes don't outweigh the others of their series
    /// </summary>
    private Dictionary<string, double> GetShares(IEnumerable<FoundGenre> genres)
    {
        var all = genres
            .SelectMany(g => Split(g.Name).DistinctBy(p => p.Key).Select(p => (p.Key, Votes: Math.Max(g.Votes, 1))))
            .GroupBy(g => g.Key, g => g.Votes)
            .ToList();
        var keys = all.Select(g => g.Key).ToHashSet();
        all.RemoveAll(g => _combinations.GetValueOrDefault(g.Key, []).Any(keys.Contains));

        var agreed = all.Where(g => g.Max() > 1 || _bookCounts[g.Key] >= _minBooks).ToList();
        // The first book of its kind
        if (agreed.Count == 0) agreed = all;

        var total = (double) agreed.Sum(g => g.Sum());
        return agreed.ToDictionary(g => g.Key, g => g.Sum() / total);
    }

    /// <returns>Two genres that are both more common than their combination, which "Legal Thriller" does not have</returns>
    private string[]? FindParts(string key)
    {
        return Enumerable.Range(1, key.Length - 1)
            .Select(i => new[] { key[..i], key[i..] })
            .FirstOrDefault(parts => Array.TrueForAll(parts, p => _bookCounts.GetValueOrDefault(p) > _bookCounts[key]));
    }

    private static IEnumerable<(string Key, string Name)> Split(string genre)
    {
        return genre.Split(Separators)
            .Select(n => n.Trim(' ', '"', '\'', '[', ']', '.', '-'))
            .Select(n => (Key: GetKey(n), Name: n))
            .Where(g => g.Key.Length > 0 && !SaysNothing.Contains(g.Key));
    }

    /// <summary>
    /// The same for "Science-Fiction" and "science fiction", and for "Thriller" and "Thrillers"
    /// </summary>
    private static string GetKey(string name)
    {
        var key = name.ToNormalized();
        if (key.Length > 3 && key.EndsWith('s')) key = key[..^1];

        return OtherSpellings.GetValueOrDefault(key, key);
    }

    private static string GetUsualSpelling(IEnumerable<string> names)
    {
        var name = names.CountBy(n => n).OrderByDescending(n => n.Value).ThenBy(n => n.Key, StringComparer.Ordinal).First().Key;
        return char.ToUpperInvariant(name[0]) + name[1..];
    }
}
