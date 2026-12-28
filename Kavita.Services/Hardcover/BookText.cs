using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Kavita.Services.Hardcover;

/// <summary>
/// Compares text the way people do: without case, accents and punctuation
/// </summary>
internal static class BookText
{
    private static readonly Dictionary<string, string> NumberWords = new()
    {
        ["one"] = "1", ["two"] = "2", ["three"] = "3", ["four"] = "4", ["five"] = "5", ["six"] = "6", ["seven"] = "7",
        ["first"] = "1", ["second"] = "2", ["third"] = "3", ["fourth"] = "4", ["fifth"] = "5",
        ["i"] = "1", ["ii"] = "2", ["iii"] = "3", ["iv"] = "4", ["v"] = "5", ["vi"] = "6", ["vii"] = "7"
    };

    public static string Normalize(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || !char.IsLetterOrDigit(c)) continue;

            builder.Append(char.ToLowerInvariant(c));
        }

        // The Polish ł is a letter of its own, so removing accents leaves it alone
        return builder.Replace('ł', 'l').ToString();
    }

    /// <summary>
    /// The numbers among normalized words, however they are written. They tell the volumes of a series apart
    /// </summary>
    public static HashSet<string> GetNumbers(IEnumerable<string> words)
    {
        return words
            .Select(w => NumberWords.GetValueOrDefault(w, w))
            .Where(w => w.All(char.IsDigit))
            .ToHashSet();
    }

    /// <summary>
    /// Allows a typo or another spelling, like "Colour" and "Color", in text long enough for that to be no coincidence
    /// </summary>
    public static bool IsNearlyEqual(string a, string b, int minLength)
    {
        if (a == b) return true;

        var length = Math.Min(a.Length, b.Length);
        if (length < minLength) return false;

        var allowed = Math.Min(3, 1 + length / 16);
        return Math.Abs(a.Length - b.Length) <= allowed && GetEditDistance(a, b) <= allowed;
    }

    private static int GetEditDistance(string a, string b)
    {
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var replaced = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                current[j] = Math.Min(replaced, Math.Min(previous[j], current[j - 1]) + 1);
            }

            previous = current;
        }

        return previous[b.Length];
    }
}
