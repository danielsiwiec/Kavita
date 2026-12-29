using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Flurl;
using Flurl.Http;
using HtmlAgilityPack;
using Kavita.Common;
using Kavita.Services.BookSync;

namespace Kavita.Services.Goodreads;

/// <summary>
/// Reads the shelves of a public Goodreads profile
/// </summary>
/// <remarks>
/// Goodreads stopped serving shelves as RSS feeds in October 2026. This uses the shelf widget it offers for embedding on other sites, which
/// returns at most 100 books and has no paging. Reading a shelf from both ends covers 200
/// </remarks>
public sealed partial class GoodreadsShelfReader(GoodreadsClient client)
{
    private const int MaxBooks = 100;
    private const string NewestFirst = "d";
    private const string OldestFirst = "a";
    private static readonly (string Name, int Status)[] Shelves =
    [
        ("to-read", TrackedBook.WantToRead), ("currently-reading", TrackedBook.CurrentlyReading), ("read", TrackedBook.Read)
    ];

    private sealed record ShelfPage(List<TrackedBook> Books, bool HasUnreadableBooks);

    /// <exception cref="FlurlHttpException">Goodreads could not be read</exception>
    /// <exception cref="KavitaException">Goodreads answered with something other than the shelf</exception>
    public async Task<GoodreadsShelves> Read(int goodreadsUserId, CancellationToken ct = default)
    {
        var books = new List<TrackedBook>();
        var incomplete = new List<int>();
        foreach (var (name, status) in Shelves)
        {
            var newest = await GetPage(goodreadsUserId, name, status, NewestFirst, ct);
            var oldest = await GetPage(goodreadsUserId, name, status, OldestFirst, ct);

            books.AddRange(newest.Books.Concat(oldest.Books).DistinctBy(b => b.BookId));
            if (!IsWholeShelf(newest, oldest)) incomplete.Add(status);
        }

        return new GoodreadsShelves(goodreadsUserId, books, incomplete);
    }

    /// <returns>False when there is no such profile, or it is not public</returns>
    public async Task<bool> IsPublic(int goodreadsUserId, CancellationToken ct = default)
    {
        return FindShelf(await GetWidget(goodreadsUserId, Shelves[0].Name, NewestFirst, ct)) == Shelves[0].Name;
    }

    /// <summary>
    /// The two ends of the shelf only share a book when nothing is missing in between
    /// </summary>
    private static bool IsWholeShelf(ShelfPage newest, ShelfPage oldest)
    {
        if (newest.HasUnreadableBooks || oldest.HasUnreadableBooks) return false;

        var newestIds = newest.Books.ConvertAll(b => b.BookId);
        var oldestIds = oldest.Books.ConvertAll(b => b.BookId);
        if (newestIds.Count == 0 && oldestIds.Count == 0) return true;

        // The same order twice means Goodreads ignored the sort, so both pages are the same end of the shelf
        var isSortIgnored = newestIds.Count > 1 && newestIds.SequenceEqual(oldestIds);

        return !isSortIgnored && newestIds.Intersect(oldestIds).Any();
    }

    private async Task<ShelfPage> GetPage(int goodreadsUserId, string shelf, int status, string order, CancellationToken ct)
    {
        var widget = await GetWidget(goodreadsUserId, shelf, order, ct);
        var returnedShelf = FindShelf(widget) ?? throw new KavitaException($"Goodreads has no public shelves for user {goodreadsUserId}");
        if (returnedShelf != shelf) throw new KavitaException($"Goodreads returned the shelf '{returnedShelf}' instead of '{shelf}'");

        var entries = widget.SelectNodes("//*[starts-with(@class, 'gr_custom_each_container_')]")?.ToList() ?? [];
        var books = entries.Select(entry => ParseBook(entry, status)).OfType<TrackedBook>().ToList();

        return new ShelfPage(books, books.Count != entries.Count);
    }

    private async Task<HtmlNode> GetWidget(int goodreadsUserId, string shelf, string order, CancellationToken ct)
    {
        var script = await client.Get($"review/custom_widget/{goodreadsUserId}.kavita", new
        {
            shelf,
            sort = "date_added",
            order,
            num_books = MaxBooks,
            show_title = 1,
            show_author = 1,
            show_cover = 1,
            cover_size = "small",
            // Goodreads caches by this Id and then ignores the shelf and order, so it must never repeat
            widget_id = Random.Shared.NextInt64(100_000_000_000, 1_000_000_000_000)
        }, ct);

        var widgetCode = WidgetCodeRegex().Match(script);
        if (!widgetCode.Success) throw new KavitaException("Goodreads did not return a shelf");

        var document = new HtmlDocument();
        document.LoadHtml(UnescapeJavaScript(widgetCode.Groups["html"].Value));
        return document.DocumentNode;
    }

    private static string? FindShelf(HtmlNode widget)
    {
        var link = SelectByClass(widget, "gr_custom_header_", "//a[@href]");
        return link == null ? null : new Url(GetAttribute(link, "href")).QueryParams.FirstOrDefault("shelf")?.ToString();
    }

    private static TrackedBook? ParseBook(HtmlNode entry, int status)
    {
        var titleLink = SelectByClass(entry, "gr_custom_title_", "//a[@href]");
        var title = titleLink == null ? string.Empty : GetText(titleLink);
        // Only the cover tells which book it is
        var cover = SelectByClass(entry, "gr_custom_book_container_", "//img[@src]");
        var bookId = cover == null ? Match.Empty : CoverBookIdRegex().Match(GetAttribute(cover, "src"));
        var reviewId = titleLink == null ? Match.Empty : ReviewIdRegex().Match(GetAttribute(titleLink, "href"));
        if (title.Length == 0 || !reviewId.Success) return null;

        var authorLink = SelectByClass(entry, "gr_custom_author_", "//a");
        // Books without a cover still have a title. The numbers of entries are too long, but only have to differ
        var id = bookId.Success ? int.Parse(bookId.Groups["id"].Value) : -(int) (long.Parse(reviewId.Groups["id"].Value) % int.MaxValue) - 1;

        return new TrackedBook
        {
            Id = id,
            BookId = id,
            Status = status,
            Title = title,
            Authors = authorLink == null ? [] : [GetText(authorLink)],
            // Not known, but only the user removes books there
            HasDetails = false
        };
    }

    /// <summary>
    /// Goodreads appends the widget Id to every class name
    /// </summary>
    private static HtmlNode? SelectByClass(HtmlNode node, string classPrefix, string child)
    {
        return node.SelectSingleNode($".//*[starts-with(@class, '{classPrefix}')]{child}");
    }

    private static string GetAttribute(HtmlNode node, string name)
    {
        return HtmlEntity.DeEntitize(node.GetAttributeValue(name, string.Empty));
    }

    private static string GetText(HtmlNode node)
    {
        return WhitespaceRegex().Replace(HtmlEntity.DeEntitize(node.InnerText), " ").Trim();
    }

    private static string UnescapeJavaScript(string value)
    {
        return JavaScriptEscapeRegex().Replace(value, match =>
        {
            var escaped = match.Groups["char"].Value;
            return escaped switch
            {
                "n" or "r" or "t" => " ",
                ['u', .. var hex] when hex.Length == 4 => ((char) Convert.ToInt32(hex, 16)).ToString(),
                _ => escaped
            };
        });
    }

    [GeneratedRegex(@"var widget_code = '(?<html>[^'\\]*(?:\\.[^'\\]*)*)'", RegexOptions.Singleline)]
    private static partial Regex WidgetCodeRegex();

    [GeneratedRegex(@"\\(?<char>u[0-9a-fA-F]{4}|.)", RegexOptions.Singleline)]
    private static partial Regex JavaScriptEscapeRegex();

    [GeneratedRegex(@"/review/show/(?<id>\d+)")]
    private static partial Regex ReviewIdRegex();

    [GeneratedRegex(@"/books/\d+[a-z]*/(?<id>\d{1,9})\.")]
    private static partial Regex CoverBookIdRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}

/// <param name="UserId">Whose they are</param>
/// <param name="Books">On the three shelves every book is on one of</param>
/// <param name="IncompleteShelves">By <see cref="TrackedBook.Status"/>, those with more books than Goodreads shows</param>
public sealed record GoodreadsShelves(int UserId, List<TrackedBook> Books, List<int> IncompleteShelves)
{
    public bool IsComplete(int status) => !IncompleteShelves.Contains(status);
}
