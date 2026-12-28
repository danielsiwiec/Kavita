using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kavita.Common;

namespace Kavita.Services.Hardcover;

/// <summary>
/// The books the owner of the API key keeps track of on Hardcover
/// </summary>
public sealed class HardcoverShelf(HardcoverClient client)
{
    private const int PageSize = 500;
    private const string ReadPage = """
        query($after: Int!, $limit: Int!) {
          me {
            id
            user_books(where: {id: {_gt: $after}}, order_by: {id: asc}, limit: $limit) {
              id book_id status_id rating has_review private_notes owned
              book { title cached_contributors }
            }
          }
        }
        """;
    private const string AddBook = "mutation($bookId: Int!, $status: Int!) { insert_user_book(object: {book_id: $bookId, status_id: $status}) { id error } }";
    private const string RemoveBook = "mutation($id: Int!) { delete_user_book(id: $id) { id } }";

    public async Task<TrackedBooks> Read(string apiKey, CancellationToken ct = default)
    {
        var books = new List<TrackedBook>();
        while (true)
        {
            var after = books.Count > 0 ? books[^1].Id : 0;
            var data = await client.Query(apiKey, ReadPage, new { after, limit = PageSize }, ct);
            var user = data.GetList("me").FirstOrDefault();
            if (!user.TryGet("user_books", out _)) throw new KavitaException("Hardcover did not say whose shelf it is");

            var page = user.GetList("user_books").Select(ToTrackedBook).ToList();
            books.AddRange(page);
            // Only an empty page is surely the last. Hardcover may answer with fewer books than asked for
            if (page.Count == 0) return new TrackedBooks(user.GetNumber("id"), books);
        }
    }

    public async Task AddToWantToRead(string apiKey, int bookId, CancellationToken ct = default)
    {
        var data = await client.Query(apiKey, AddBook, new { bookId, status = TrackedBook.WantToRead }, ct);
        var error = data.TryGet("insert_user_book", out var result) ? result.GetText("error") : "no answer";
        if (error.Length > 0) throw new KavitaException($"Hardcover did not add the book: {error}");
    }

    public Task Remove(string apiKey, TrackedBook book, CancellationToken ct = default)
    {
        return client.Query(apiKey, RemoveBook, new { id = book.Id }, ct);
    }

    private static TrackedBook ToTrackedBook(JsonElement entry)
    {
        entry.TryGet("book", out var book);

        return new TrackedBook
        {
            Id = entry.GetNumber("id"),
            BookId = entry.GetNumber("book_id"),
            Status = entry.GetNumber("status_id"),
            Title = book.GetText("title"),
            Authors = book.GetList("cached_contributors")
                .Where(c => c.GetText("contribution") is "" or "Author")
                .Select(c => c.TryGet("author", out var author) ? author.GetText("name") : string.Empty)
                .ToList(),
            HasDetails = entry.TryGet("rating", out _) || entry.IsTrue("has_review") || entry.IsTrue("owned") || !string.IsNullOrWhiteSpace(entry.GetText("private_notes"))
        };
    }
}

/// <param name="UserId">On Hardcover</param>
/// <param name="Books">With any status, also those already read</param>
public sealed record TrackedBooks(int UserId, List<TrackedBook> Books);

public sealed record TrackedBook
{
    public const int WantToRead = 1;

    public required int Id { get; init; }
    public required int BookId { get; init; }
    public required int Status { get; init; }
    public required string Title { get; init; }
    public required List<string> Authors { get; init; }
    /// <summary>
    /// Removing it would lose something the user added on Hardcover, like a rating or notes
    /// </summary>
    public required bool HasDetails { get; init; }
}
