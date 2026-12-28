using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Kavita.Services.Hardcover;

/// <summary>
/// A book title taken apart, so differently written titles of the same book can be recognized
/// </summary>
internal sealed partial class BookTitle
{
    private const int MinPartLength = 5;
    private const int MinLengthForTypos = 8;
    private const int MinLengthForCutOffs = 20;
    private const int MinWordsForAnyOrder = 3;

    private static readonly HashSet<string> InsignificantWords =
    [
        "a", "an", "and", "for", "from", "in", "is", "of", "on", "or", "the", "to", "what", "with", "your",
        "novel", "memoir", "edition"
    ];

    private readonly string _main;
    private readonly string _subtitle;
    private readonly HashSet<string> _words;
    private readonly HashSet<string> _subtitleWords;
    private readonly HashSet<string> _numbers;
    private readonly bool _isVolume;

    public string Full { get; }

    public BookTitle(string title)
    {
        var cleaned = Clean(title);
        var parts = SubtitleSeparatorRegex().Split(cleaned, 2);
        var hasSubtitle = parts.Length == 2 && BookText.Normalize(parts[0]).Length > 0;
        var subtitle = hasSubtitle ? parts[1] : string.Empty;

        Full = NormalizeTitle(cleaned);
        _main = hasSubtitle ? NormalizeTitle(parts[0]) : Full;
        _subtitle = NormalizeTitle(subtitle);
        _isVolume = VolumeRegex().IsMatch(subtitle);

        var words = GetWords(cleaned);
        _numbers = BookText.GetNumbers(words);
        _words = words.Except(InsignificantWords).ToHashSet();
        _subtitleWords = GetWords(subtitle).Except(InsignificantWords).ToHashSet();
    }

    /// <summary>
    /// One side may leave the subtitle out, and editions word it differently: "A History of Tomorrow" and "A Brief History of
    /// Tomorrow". Subtitles with less in common are different books, like "Dune: House Atreides" and "Dune: House Harkonnen"
    /// </summary>
    public bool HasSameMainTitle(BookTitle other)
    {
        return _main == other._main && HasSimilarSubtitle(other);
    }

    /// <summary>
    /// "The Two Towers" is "The Lord of the Rings: The Two Towers"
    /// </summary>
    public bool IsNamedPart(BookTitle other)
    {
        return IsPart(_subtitle, other) || IsPart(other._subtitle, this);

        static bool IsPart(string subtitle, BookTitle title)
        {
            return subtitle.Length >= MinPartLength && (subtitle == title.Full || subtitle == title._main);
        }
    }

    /// <summary>
    /// The same words in another order, like "Darwin's Watch: The Science of Discworld III", a slightly different spelling, or a
    /// title cut off like "Clean Code a Handbook of Agile Software Cr"
    /// </summary>
    public bool IsNearlyEqual(BookTitle other)
    {
        if (!_numbers.SetEquals(other._numbers)) return false;

        return (_words.Count >= MinWordsForAnyOrder && _words.SetEquals(other._words))
            || BookText.IsNearlyEqual(Full, other.Full, MinLengthForTypos)
            || (Math.Min(Full.Length, other.Full.Length) >= MinLengthForCutOffs && (Full.StartsWith(other.Full) || other.Full.StartsWith(Full)))
            || (BookText.IsNearlyEqual(_main, other._main, MinLengthForTypos) && HasSimilarSubtitle(other));
    }

    /// <summary>
    /// Whether the titles have enough in common for a matching Id to be believed. Files sometimes carry the Id of another book
    /// </summary>
    public bool IsPlausible(BookTitle other)
    {
        var shared = _words.Count(other._words.Contains);
        return shared >= 0.5 * Math.Min(_words.Count, other._words.Count) || BookText.IsNearlyEqual(Full, other.Full, MinLengthForTypos);
    }

    /// <summary>
    /// Like "The Hunger Games: Catching Fire" in the series "The Hunger Games"
    /// </summary>
    public bool StartsWithSeries(string seriesName)
    {
        return _subtitle.Length > 0 && _main == NormalizeTitle(seriesName);
    }

    public bool HasSubtitle => _subtitle.Length > 0;

    /// <summary>
    /// What to search for: just the main title, as subtitles and editions are worded differently everywhere
    /// </summary>
    public static string GetSearchText(string title)
    {
        var mainTitle = Clean(title).Split(':', '(')[0].Trim();
        return mainTitle.Length > 0 ? mainTitle : title;
    }

    private bool HasSimilarSubtitle(BookTitle other)
    {
        if (_subtitleWords.Count == 0) return !other._isVolume;
        if (other._subtitleWords.Count == 0) return !_isVolume;
        if (_subtitleWords.SetEquals(other._subtitleWords)) return true;
        if (!BookText.GetNumbers(_subtitleWords).SetEquals(BookText.GetNumbers(other._subtitleWords))) return false;

        var shared = _subtitleWords.Count(other._subtitleWords.Contains);
        return shared >= 2 && shared >= 0.8 * Math.Min(_subtitleWords.Count, other._subtitleWords.Count);
    }

    private static string Clean(string title)
    {
        // Files put the series behind the title: "Leviathan Wakes (The Expanse, #1)"
        var cleaned = TrailingParenthesesRegex().Replace(title, string.Empty);
        if (string.IsNullOrWhiteSpace(cleaned)) cleaned = title;

        cleaned = EditionRegex().Replace(cleaned, string.Empty);
        return TrailingArticleRegex().Replace(cleaned, string.Empty);
    }

    private static string NormalizeTitle(string title)
    {
        return BookText.Normalize(LeadingArticleRegex().Replace(title.Trim(), string.Empty).Replace("&", "and"));
    }

    private static List<string> GetWords(string title)
    {
        return WordSeparatorRegex().Split(title).Select(BookText.Normalize).Where(w => w.Length > 0).ToList();
    }

    [GeneratedRegex(@"(?:\s*\((?:[^()]|\([^()]*\))*\))+\s*$")]
    private static partial Regex TrailingParenthesesRegex();

    /// <summary>
    /// " Edition", ", 2nd Edition", ": Revised and Updated Edition" and " 2ed"
    /// </summary>
    [GeneratedRegex(@"(?:[\s,:–-]+(?:the|and|\d+(?:st|nd|rd|th)|first|second|third|fourth|fifth|new|revised|updated|expanded|special|deluxe|illustrated|international|anniversary|beta|kindle))*\s+edition\s*$|[\s,]+\d+(?:st|nd|rd|th)?\s?ed\.?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex EditionRegex();

    /// <summary>
    /// "Pragmatic Programmer, The: From Journeyman to Master"
    /// </summary>
    [GeneratedRegex(@",\s*(?:the|an|a)(?=\s*(?::|$))", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingArticleRegex();

    [GeneratedRegex(@"^(?:the|an|a)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingArticleRegex();

    [GeneratedRegex(@"[:;]|\s[-–—,]\s|(?<=[?!])\s")]
    private static partial Regex SubtitleSeparatorRegex();

    [GeneratedRegex(@"^\s*(?:(?:volume|vol|book|part|no)\b\.?\s*(?:\d|[ivx]+\b|one|two|three|four|five|six|seven)|#?\d+\s*(?:$|:))", RegexOptions.IgnoreCase)]
    private static partial Regex VolumeRegex();

    [GeneratedRegex(@"[\s:–—-]+")]
    private static partial Regex WordSeparatorRegex();
}
