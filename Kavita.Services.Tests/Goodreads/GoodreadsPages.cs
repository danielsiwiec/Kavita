using System.Text.Json;

namespace Kavita.Services.Tests.Goodreads;

/// <summary>
/// Answers like the search box and the book pages of Goodreads
/// </summary>
internal static class GoodreadsPages
{
    internal sealed record Book(int Id, string Title, string Author, double Rating = 4.1, int Ratings = 100, string? Isbn = null, string[]? Genres = null)
    {
        public string Slug => $"{Id}-{Title.ToLowerInvariant().Replace(' ', '-').Replace("'", "-")}";
    }

    public static string Search(params Book[] books)
    {
        return JsonSerializer.Serialize(books.Select(b => new
        {
            bookId = $"{b.Id}",
            workId = "7",
            bookUrl = $"/book/show/{b.Slug}",
            title = b.Title,
            avgRating = b.Ratings == 0 ? (object) 0.0 : b.Rating.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
            ratingsCount = b.Ratings,
            author = new { id = 58, name = b.Author }
        }));
    }

    /// <summary>
    /// The page also mentions other books, which have hardly any data
    /// </summary>
    public static string Page(Book book)
    {
        var state = new Dictionary<string, object>
        {
            ["ROOT_QUERY"] = new { __typename = "Query" },
            ["Book:kca://book/other"] = new { __typename = "Book", legacyId = 999, webUrl = "https://www.goodreads.com/book/show/999-other" },
            ["Work:kca://work/1"] = new { __typename = "Work", stats = new { averageRating = book.Rating, ratingsCount = book.Ratings } },
            ["Book:kca://book/1"] = new
            {
                __typename = "Book",
                legacyId = book.Id,
                title = book.Title,
                webUrl = $"https://www.goodreads.com/book/show/{book.Slug}",
                bookGenres = (book.Genres ?? []).Select(g => new { __typename = "BookGenre", genre = new { __typename = "Genre", name = g } }),
                details = new { isbn13 = book.Isbn, isbn = (string?) null, numPages = 300 },
                work = new { __ref = "Work:kca://work/1" }
            }
        };
        var data = JsonSerializer.Serialize(new { props = new { pageProps = new { apolloState = state } } });

        return $"""<html><head><title>{book.Title}</title></head><body><script id="__NEXT_DATA__" type="application/json">{data}</script></body></html>""";
    }
}
