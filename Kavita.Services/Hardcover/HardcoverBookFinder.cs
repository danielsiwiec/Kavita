using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.DTOs.Hardcover;

namespace Kavita.Services.Hardcover;

/// <summary>
/// Finds library books on Hardcover
/// </summary>
public sealed class HardcoverBookFinder(HardcoverClient client)
{
    public const int BatchSize = 100;
    /// <summary>
    /// An average of fewer says little
    /// </summary>
    private const int MinRatings = 3;
    /// <summary>
    /// Most books have a handful of genres, but some have dozens with a single vote
    /// </summary>
    private const int MaxGenres = 30;

    private const string BookFields = "id slug title users_count rating ratings_count cached_tags";
    private const string ByTitle = "query($text: String!) { search(query: $text, query_type: \"Book\", per_page: 5, page: 1) { results } }";
    private static readonly NumberQuery ById = new("books", ["id"],
        $"query($ids: [Int!]) {{ books(where: {{id: {{_in: $ids}}}}) {{ {BookFields} }} }}");
    private static readonly NumberQuery ByGoodreadsId = new("book_mappings", ["external_id"],
        $"query($ids: [String!]) {{ book_mappings(where: {{external_id: {{_in: $ids}}, platform_id: {{_eq: 1}}}}, limit: 500) {{ external_id book {{ {BookFields} }} }} }}");
    private static readonly NumberQuery ByIsbn = new("editions", ["isbn_13", "isbn_10"],
        $"query($ids: [String!]) {{ editions(where: {{_or: [{{isbn_13: {{_in: $ids}}}}, {{isbn_10: {{_in: $ids}}}}]}}, limit: 500) {{ isbn_13 isbn_10 book {{ {BookFields} }} }} }}");

    private sealed record NumberQuery(string ResultName, string[] NumberFields, string Text);

    /// <summary>
    /// Looks up to <see cref="BatchSize"/> books up at once: by the Id an earlier lookup found, the Goodreads Id in their web links, and ISBN
    /// </summary>
    /// <returns>Found books by Chapter Id</returns>
    public async Task<Dictionary<int, HardcoverBook>> FindByNumber(string apiKey, IList<LibraryBookDto> books, Func<LibraryBookDto, int?> getKnownId, CancellationToken ct = default)
    {
        var found = new Dictionary<int, HardcoverBook>();
        await Add(ById, b => getKnownId(b)?.ToString(), (_, _) => true);
        await Add(ByGoodreadsId, b => BookLink.FindGoodreadsId(b.WebLinks), (_, _) => true);
        // Files do carry the ISBN of another book
        await Add(ByIsbn, GetIsbn, (book, result) => IsSameBook(book, result.Title, book.Authors.Take(1)));

        return found;

        async Task Add(NumberQuery query, Func<LibraryBookDto, string?> getNumber, Func<LibraryBookDto, HardcoverBook, bool> isMatch)
        {
            var rest = books.Where(b => !found.ContainsKey(b.ChapterId)).ToList();
            foreach (var (chapterId, book) in await FindAll(apiKey, query, rest, getNumber, isMatch, ct))
            {
                found[chapterId] = book;
            }
        }
    }

    /// <summary>
    /// Whether a book found by number needs no search by title. Some numbers lead to a duplicate nobody gave a genre, and some
    /// files carry the number of another book. A different title can also be a translation, so it is better than nothing
    /// </summary>
    public static bool IsCertain(LibraryBookDto book, HardcoverBook found)
    {
        return found.Genres.Count > 0 && new BookTitle(GetTitle(book)).IsPlausible(new BookTitle(found.Title));
    }

    /// <returns>Null when it was not found</returns>
    public async Task<HardcoverBook?> FindByTitle(string apiKey, LibraryBookDto book, CancellationToken ct = default)
    {
        var text = $"{BookTitle.GetSearchText(GetTitle(book))} {book.Authors.FirstOrDefault()}".Trim();
        if (text.Length == 0) return null;

        var data = await client.Query(apiKey, ByTitle, new { text }, ct);
        if (!data.TryGet("search", out var search) || !search.TryGet("results", out var results)) return null;

        var matches = results.GetList("hits")
            .Select(hit => hit.GetProperty("document"))
            .Where(document => IsSameBook(book, document.GetText("title"), document.GetList("author_names").Select(a => a.ToString())))
            .Select(document => ToBook(document, document.GetList("genres").Select(genre => new HardcoverGenre(genre.ToString(), 1))))
            .ToList();

        return matches.Find(m => m.Genres.Count > 0) ?? matches.FirstOrDefault();
    }

    private async Task<Dictionary<int, HardcoverBook>> FindAll(string apiKey, NumberQuery query, List<LibraryBookDto> books, Func<LibraryBookDto, string?> getNumber,
        Func<LibraryBookDto, HardcoverBook, bool> isMatch, CancellationToken ct)
    {
        var numbers = books.Select(getNumber).OfType<string>().Distinct().ToList();
        if (numbers.Count == 0) return [];

        object ids = query == ById ? numbers.ConvertAll(int.Parse) : numbers;
        var data = await client.Query(apiKey, query.Text, new { ids }, ct);
        var results = data.GetList(query.ResultName)
            .Select(result => (Result: result, Book: ToBook(result.TryGet("book", out var book) ? book : result)))
            // Some numbers belong to no book
            .Where(r => r.Book.Id > 0)
            .SelectMany(r => query.NumberFields.Select(field => (Number: r.Result.GetText(field), r.Book)))
            .ToLookup(r => r.Number, r => r.Book);

        return books
            .Select(book => (book.ChapterId, Match: results[getNumber(book) ?? string.Empty]
                .Where(result => isMatch(book, result))
                .OrderByDescending(result => result.Genres.Count > 0)
                .ThenByDescending(result => result.Readers)
                .FirstOrDefault()))
            .Where(b => b.Match != null)
            .ToDictionary(b => b.ChapterId, b => b.Match!);
    }

    private static bool IsSameBook(LibraryBookDto book, string title, IEnumerable<string> authors) => new BookMatcher([book]).Match(title, authors) != null;

    private static string GetTitle(LibraryBookDto book) => string.IsNullOrWhiteSpace(book.Title) ? book.SeriesName : book.Title;

    private static string? GetIsbn(LibraryBookDto book)
    {
        var isbn = string.Concat((book.Isbn ?? string.Empty).Where(char.IsLetterOrDigit)).ToUpperInvariant();
        return isbn.Length is 10 or 13 ? isbn : null;
    }

    private static HardcoverBook ToBook(JsonElement book)
    {
        return ToBook(book, book.TryGet("cached_tags", out var tags)
            ? tags.GetList("Genre")
                .Select(g => new HardcoverGenre(g.GetText("tag"), g.GetNumber("count")))
                .OrderByDescending(g => g.Votes)
            : []);
    }

    private static HardcoverBook ToBook(JsonElement book, IEnumerable<HardcoverGenre> genres)
    {
        var rating = (float) Math.Round(book.GetDecimal("rating"), 2);
        var isRated = rating > 0 && book.GetNumber("ratings_count") >= MinRatings;

        return new HardcoverBook(book.GetNumber("id"), book.GetText("slug"), book.GetText("title"), book.GetNumber("users_count"),
            isRated ? rating : null, genres.Take(MaxGenres).ToList());
    }
}
