using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Kavita.Services.Hardcover;

/// <summary>
/// The name of an author, which files write in many ways: "Herbert Brian", "King, Stephen", "Senator Bernie Sanders"
/// </summary>
internal sealed partial class BookAuthor
{
    private const int MinLengthForTypos = 7;

    private static readonly HashSet<string> Suffixes = ["jr", "sr", "ii", "iii", "iv", "phd", "md"];
    private static readonly HashSet<string> Placeholders = ["unknown", "unknownauthor", "na", "none"];

    private readonly List<string> _words;
    private string First => _words[0];
    private string Last => _words[^1];
    /// <summary>
    /// Initials of everything in front of the last name, or of the only name
    /// </summary>
    private IEnumerable<char> Initials => _words.Take(_words.Count == 1 ? 1 : _words.Count - 1).Select(w => w[0]);

    private BookAuthor(IEnumerable<string> words)
    {
        _words = words.ToList();
    }

    public static BookAuthor? Parse(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || Placeholders.Contains(BookText.Normalize(name))) return null;

        var parts = ParenthesesRegex().Replace(name, " ").Split(',', 2);
        var words = GetWords(parts.Length == 2 ? $"{parts[1]} {parts[0]}" : parts[0]);

        return words.Count == 0 ? null : new BookAuthor(words);
    }

    /// <summary>
    /// Authors of a library book, where one entry may name several people and one person may be spread over several entries
    /// </summary>
    public static List<BookAuthor> ParseAll(IEnumerable<string> names)
    {
        var authors = names.SelectMany(n => PeopleSeparatorRegex().Split(n)).Select(Parse).OfType<BookAuthor>().ToList();

        // "Baxter; Stephen; Pratchett; Terry" comes from "Baxter, Stephen; Pratchett, Terry"
        var pieces = authors.Where(a => a._words.Count == 1).Select(a => a.Last).ToList();
        if (pieces.Count > 1) authors.Add(new BookAuthor(pieces));

        return authors;
    }

    public bool IsSamePerson(BookAuthor other)
    {
        if (BookText.IsNearlyEqual(Last, other.Last, MinLengthForTypos))
        {
            // "V.E. Schwab" is "Victoria Schwab", and "Senator Bernie Sanders" is "Bernie Sanders", but Frank Herbert is not Brian
            return Initials.Contains(other.First[0]) || other.Initials.Contains(First[0]);
        }

        return ContainsFullName(other) || other.ContainsFullName(this);
    }

    /// <summary>
    /// The first and last name in any order and position, with one of them possibly down to an initial
    /// </summary>
    private bool ContainsFullName(BookAuthor other)
    {
        return other._words.Count > 1 && _words.Contains(other.Last)
            && _words.Exists(w => w != other.Last && IsSameFirstName(w, other.First));
    }

    private static bool IsSameFirstName(string a, string b)
    {
        return a == b || (a.Length == 1 && b.StartsWith(a)) || (b.Length == 1 && a.StartsWith(b));
    }

    private static List<string> GetWords(string name)
    {
        return NameSeparatorRegex().Split(name)
            .Select(BookText.Normalize)
            .Where(w => w.Length > 0 && !Suffixes.Contains(w))
            .ToList();
    }

    [GeneratedRegex(@"\([^()]*\)")]
    private static partial Regex ParenthesesRegex();

    [GeneratedRegex(@"\s*[;&]\s*|\s+and\s+", RegexOptions.IgnoreCase)]
    private static partial Regex PeopleSeparatorRegex();

    [GeneratedRegex(@"[\s.]+")]
    private static partial Regex NameSeparatorRegex();
}
