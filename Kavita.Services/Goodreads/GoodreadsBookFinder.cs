using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Flurl.Http;
using Kavita.Common;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Services.BookSync;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Goodreads;

/// <summary>
/// Finds library books on Goodreads
/// </summary>
/// <remarks>
/// The suggestions of the search box know the average rating. Genres and ISBN are only on the page of a book, which is much bigger, and
/// sometimes only shown to browsers. Then the search has to do, and the next run tries the page again
/// </remarks>
public sealed partial class GoodreadsBookFinder(GoodreadsClient client, ILogger<GoodreadsBookFinder> logger)
{
    /// <summary>
    /// An average of fewer says little
    /// </summary>
    private const int MinRatings = 3;
    private const int MaxPageFailuresInARow = 3;

    private int _pageFailures;
    private int _lastFailedPage;

    /// <summary>
    /// Goodreads does not show pages at the moment, so they are no longer asked for
    /// </summary>
    public bool HasGivenUpOnPages { get; private set; }

    /// <param name="book"></param>
    /// <param name="goodreadsId">From the file. Some files carry the one of another book</param>
    /// <param name="withPage">Also read its page</param>
    /// <param name="ct"></param>
    /// <returns>Null when it was not found</returns>
    /// <exception cref="FlurlHttpException">Goodreads could not be read</exception>
    /// <exception cref="KavitaException">Goodreads answered with something else</exception>
    public async Task<FoundBook?> Find(LibraryBookDto book, int? goodreadsId, bool withPage, CancellationToken ct = default)
    {
        var page = withPage && goodreadsId != null ? await TryReadPage(goodreadsId.Value, ct) : null;
        if (page != null && new BookTitle(GetTitle(book)).IsPlausible(new BookTitle(page.Title))) return page;

        var found = await Search(book, goodreadsId, ct);
        if (found != null && page?.Id == found.Id) return page;
        if (found != null) return withPage ? await TryReadPage(found.Id, ct) ?? found : found;

        // A different title can also be a translation, so the Id is better than nothing
        return page ?? (goodreadsId != null ? await ReadPage(goodreadsId.Value, ct) : null);
    }

    /// <returns>Null when there is no such book, or Goodreads does not show the page</returns>
    public async Task<FoundBook?> TryReadPage(int bookId, CancellationToken ct = default)
    {
        if (HasGivenUpOnPages || bookId == _lastFailedPage) return null;

        try
        {
            return await ReadPage(bookId, ct);
        }
        catch (Exception ex) when (GoodreadsClient.IsFailure(ex))
        {
            logger.LogWarning("Could not read the page of book {BookId} on Goodreads: {Message}", bookId, ex.Message);
            return null;
        }
    }

    /// <returns>Null when there is no such book</returns>
    private async Task<FoundBook?> ReadPage(int bookId, CancellationToken ct)
    {
        if (HasGivenUpOnPages) throw new KavitaException("Goodreads does not show pages at the moment");

        try
        {
            var book = ParsePage(await client.Get($"book/show/{bookId}", ct: ct), bookId);
            _pageFailures = 0;
            _lastFailedPage = 0;
            return book;
        }
        catch (FlurlHttpException ex) when (ex.StatusCode == 404)
        {
            return null;
        }
        catch (Exception ex) when (GoodreadsClient.IsFailure(ex))
        {
            _pageFailures++;
            _lastFailedPage = bookId;
            HasGivenUpOnPages = ex is GoodreadsBotCheckException || _pageFailures >= MaxPageFailuresInARow;
            client.Pause();
            throw;
        }
    }

    private async Task<FoundBook?> Search(LibraryBookDto book, int? goodreadsId, CancellationToken ct)
    {
        foreach (var query in GetQueries(book))
        {
            var isIsbn = query == book.Isbn;
            var results = await Search(query, isIsbn, ct);
            var match = results
                // The search names only the first author, and the file may have another one. Same ISBN and title is proof enough
                .Where(r => IsSameBook(book, r.GetText("title"), isIsbn ? book.Authors.Take(1) : GetAuthor(r)))
                .Select(ToBook)
                .Where(b => b.Id > 0)
                .OrderByDescending(b => b.Id == goodreadsId)
                .ThenByDescending(b => b.Readers)
                .FirstOrDefault();

            if (match != null) return match;
        }

        return null;
    }

    private async Task<List<JsonElement>> Search(string query, bool isIsbn, CancellationToken ct)
    {
        try
        {
            var results = JsonSerializer.Deserialize<JsonElement>(await client.Get("book/auto_complete", new { format = "json", q = query }, ct));
            return results.ValueKind == JsonValueKind.Array ? results.EnumerateArray().ToList() : throw new KavitaException("Goodreads did not answer the search");
        }
        catch (JsonException)
        {
            throw new KavitaException("Goodreads did not answer the search");
        }
        catch (FlurlHttpException ex) when (isIsbn && ex.StatusCode >= 500)
        {
            // Some ISBNs always make the search fail, and the title may still work
            return [];
        }
    }

    /// <summary>
    /// The ISBN comes first, but files do carry wrong ones. Adding the author finds books with a common title, though for
    /// bestsellers it brings up nothing but summaries and study guides
    /// </summary>
    private static IEnumerable<string> GetQueries(LibraryBookDto book)
    {
        var text = BookTitle.GetSearchText(GetTitle(book));

        return new[] { book.Isbn, text, $"{text} {book.Authors.FirstOrDefault()}".Trim() }
            .OfType<string>()
            .Where(q => q.Length > 0)
            .Distinct();
    }

    private static FoundBook ToBook(JsonElement result)
    {
        var id = result.GetNumber("bookId");
        return new FoundBook(id, GetSlug(result.GetText("bookUrl"), id), result.GetText("title"), result.GetNumber("ratingsCount"),
            GetRating(result.GetDecimal("avgRating"), result.GetNumber("ratingsCount")), [])
        {
            IsPartial = true
        };
    }

    /// <summary>
    /// The page comes with the data it was made from
    /// </summary>
    private static FoundBook ParsePage(string html, int bookId)
    {
        var data = PageDataRegex().Match(html);
        if (!data.Success) throw new KavitaException("The page has no data");

        JsonElement state = default;
        try
        {
            var root = JsonSerializer.Deserialize<JsonElement>(data.Groups["json"].Value);
            _ = root.TryGet("props", out var props) && props.TryGet("pageProps", out var pageProps) && pageProps.TryGet("apolloState", out state);
        }
        catch (JsonException)
        {
            // Same as without a book
        }

        // Other books, like those of the same author, have no title
        var entries = state.ValueKind == JsonValueKind.Object ? state.EnumerateObject().Select(e => e.Value).ToList() : [];
        var books = entries.Where(e => e.GetText("__typename") == "Book" && e.GetText("title").Length > 0).ToList();
        var book = books.Find(b => b.GetNumber("legacyId") == bookId);
        if (book.ValueKind != JsonValueKind.Object) book = books.FirstOrDefault();
        if (book.ValueKind != JsonValueKind.Object) throw new KavitaException("The page has no book");

        var stats = book.TryGet("work", out var reference) && state.TryGet(reference.GetText("__ref"), out var work) && work.TryGet("stats", out var value) ? value : default;
        var id = book.GetNumber("legacyId") is > 0 and var number ? number : bookId;
        var genres = book.GetList("bookGenres")
            .Select(g => g.TryGet("genre", out var genre) ? genre.GetText("name") : string.Empty)
            .Where(g => g.Length > 0)
            .ToList();
        book.TryGet("details", out var details);
        var isbn = details.GetText("isbn13");

        return new FoundBook(id, GetSlug(book.GetText("webUrl"), id), book.GetText("title"), stats.GetNumber("ratingsCount"),
            GetRating(stats.GetDecimal("averageRating"), stats.GetNumber("ratingsCount")),
            // Goodreads keeps the votes to itself, but the order tells who has more. Two is the least that counts
            genres.Select((name, i) => new FoundGenre(name, genres.Count - i + 1)).ToList())
        {
            Isbn = isbn.Length > 0 ? isbn : details.GetText("isbn") is { Length: > 0 } isbn10 ? isbn10 : null
        };
    }

    private static float? GetRating(decimal average, int ratings)
    {
        return average > 0 && ratings >= MinRatings ? (float) Math.Round(average, 2) : null;
    }

    private static string GetSlug(string url, int bookId)
    {
        var slug = SlugRegex().Match(url);
        return slug.Success ? slug.Groups["slug"].Value : $"{bookId}";
    }

    private static IEnumerable<string> GetAuthor(JsonElement result)
    {
        return result.TryGet("author", out var author) && author.GetText("name") is { Length: > 0 } name ? [name] : [];
    }

    private static bool IsSameBook(LibraryBookDto book, string title, IEnumerable<string> authors) => new BookMatcher([book]).Match(title, authors) != null;

    private static string GetTitle(LibraryBookDto book) => string.IsNullOrWhiteSpace(book.Title) ? book.SeriesName : book.Title;

    [GeneratedRegex("""<script id="__NEXT_DATA__"[^>]*>(?<json>.*?)</script>""", RegexOptions.Singleline)]
    private static partial Regex PageDataRegex();

    [GeneratedRegex(@"/book/show/(?<slug>\d+[^/?#]*)")]
    private static partial Regex SlugRegex();
}
