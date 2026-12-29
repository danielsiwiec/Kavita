using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Kavita.Services.BookSync;

/// <summary>
/// The page of a book among the web links of a series or chapter, which are one text separated by commas
/// </summary>
internal static partial class BookLink
{
    public const string HardcoverUrl = "https://hardcover.app/books/";
    /// <summary>
    /// Files carry the Id of a book on Goodreads, and Hardcover knows many of these
    /// </summary>
    public const string GoodreadsUrl = "https://www.goodreads.com/book/show/";

    public static string? FindGoodreadsId(string? webLinks)
    {
        var match = GoodreadsRegex().Match(webLinks ?? string.Empty);
        return match.Success ? match.Groups["id"].Value : null;
    }

    public static string? Find(string? webLinks) => Split(webLinks).FirstOrDefault(IsBookPage);

    /// <summary>
    /// Replaces the page of the book, or removes it when there is no new one. Other links stay
    /// </summary>
    public static string Set(string? webLinks, string? link)
    {
        var links = Split(webLinks).Where(l => !IsBookPage(l));
        return string.Join(',', link == null ? links : links.Append(link));
    }

    private static bool IsBookPage(string link) => GoodreadsRegex().IsMatch(link) || HardcoverRegex().IsMatch(link);

    private static IEnumerable<string> Split(string? webLinks)
    {
        return (webLinks ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    [GeneratedRegex(@"goodreads\.com/book/show/(?<id>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex GoodreadsRegex();

    [GeneratedRegex(@"hardcover\.app/books/[^/?#]", RegexOptions.IgnoreCase)]
    private static partial Regex HardcoverRegex();
}
