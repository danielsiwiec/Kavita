using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kavita.Common;
using Kavita.Models.DTOs.Hardcover;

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
    private const string ReadOne = """
        query($id: Int!) {
          me {
            user_books(where: {id: {_eq: $id}}) {
              status_id edition_id edition { pages } book { pages }
              user_book_reads(order_by: {id: asc}) { id started_at finished_at progress edition_id edition { pages } }
            }
          }
        }
        """;
    private const string ChangeStatus = "mutation($id: Int!, $status: Int!) { update_user_book(id: $id, object: {status_id: $status}) { id error } }";
    private const string AddRead = "mutation($id: Int!, $read: DatesReadInput!) { insert_user_book_read(user_book_id: $id, user_book_read: $read) { id error } }";
    private const string ChangeRead = "mutation($id: Int!, $read: DatesReadInput!) { update_user_book_read(id: $id, object: $read) { id error } }";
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

    /// <returns>The Id of the new entry</returns>
    public Task<int> Add(string apiKey, int bookId, int status, CancellationToken ct = default)
    {
        return Change(apiKey, AddBook, "insert_user_book", new { bookId, status }, ct);
    }

    /// <param name="apiKey"></param>
    /// <param name="id">Of the entry, not of the book</param>
    /// <param name="ct"></param>
    public async Task<ShelfEntry> ReadEntry(string apiKey, int id, CancellationToken ct = default)
    {
        var data = await client.Query(apiKey, ReadOne, new { id }, ct);
        var entry = data.GetList("me").SelectMany(user => user.GetList("user_books")).FirstOrDefault();
        if (entry.ValueKind != JsonValueKind.Object) throw new KavitaException("Hardcover did not show the book on the shelf");

        entry.TryGet("book", out var book);
        var pages = GetPages(entry) ?? NullIfZero(book.GetNumber("pages"));

        return new ShelfEntry
        {
            Id = id,
            Status = entry.GetNumber("status_id"),
            EditionId = NullIfZero(entry.GetNumber("edition_id")),
            Pages = pages,
            Reads = entry.GetList("user_book_reads").Select(read => new ShelfRead
            {
                Id = read.GetNumber("id"),
                StartedOn = GetDate(read, "started_at"),
                FinishedOn = GetDate(read, "finished_at"),
                Percentage = (float) read.GetDecimal("progress"),
                EditionId = NullIfZero(read.GetNumber("edition_id")),
                Pages = GetPages(read) ?? pages
            }).ToList()
        };
    }

    public Task SetStatus(string apiKey, int id, int status, CancellationToken ct = default)
    {
        return Change(apiKey, ChangeStatus, "update_user_book", new { id, status }, ct);
    }

    /// <summary>
    /// Adds a read to the entry, or changes the one with the same Id
    /// </summary>
    public Task SaveRead(string apiKey, ShelfEntry entry, ShelfRead read, CancellationToken ct = default)
    {
        // Everything is sent, as nothing says whether a missing value stays as it was
        var values = new Dictionary<string, object?>
        {
            ["started_at"] = read.StartedOn,
            ["finished_at"] = read.FinishedOn,
            ["edition_id"] = read.EditionId,
            ["progress"] = read.Percentage,
            // What Hardcover shows, and calculates its percentage from
            ["progress_pages"] = read.Pages is { } pages ? (int) MathF.Round(pages * read.Percentage / 100) : null
        };

        return read.Id == 0
            ? Change(apiKey, AddRead, "insert_user_book_read", new { id = entry.Id, read = values }, ct)
            : Change(apiKey, ChangeRead, "update_user_book_read", new { id = read.Id, read = values }, ct);
    }

    public Task Remove(string apiKey, TrackedBook book, CancellationToken ct = default)
    {
        return client.Query(apiKey, RemoveBook, new { id = book.Id }, ct);
    }

    public static async Task<HardcoverShelfResult> GetResult(Exception ex)
    {
        return await HardcoverClient.IsMissingPermission(ex) ? HardcoverShelfResult.MissingPermission : HardcoverShelfResult.Failed;
    }

    /// <summary>
    /// Hardcover answers a refused change like any other, only with an error in it
    /// </summary>
    private async Task<int> Change(string apiKey, string mutation, string name, object variables, CancellationToken ct)
    {
        var data = await client.Query(apiKey, mutation, variables, ct);
        var error = data.TryGet(name, out var result) ? result.GetText("error") : "no answer";
        if (error.Length > 0) throw new KavitaException($"Hardcover refused {name}: {error}");

        return result.GetNumber("id");
    }

    private static int? GetPages(JsonElement entry) => entry.TryGet("edition", out var edition) ? NullIfZero(edition.GetNumber("pages")) : null;

    private static int? NullIfZero(int number) => number > 0 ? number : null;

    private static DateOnly? GetDate(JsonElement read, string name) => DateOnly.TryParse(read.GetText(name), CultureInfo.InvariantCulture, out var date) ? date : null;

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
    public const int CurrentlyReading = 2;
    public const int Read = 3;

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

/// <summary>
/// One book on the shelf, with how far the user is in it
/// </summary>
public sealed record ShelfEntry
{
    public required int Id { get; init; }
    public required int Status { get; init; }
    public required int? EditionId { get; init; }
    public required int? Pages { get; init; }
    /// <summary>
    /// Every time the user read the book, the last one at the end
    /// </summary>
    public required List<ShelfRead> Reads { get; init; }
}

public sealed record ShelfRead
{
    /// <summary>
    /// 0 for a new one
    /// </summary>
    public int Id { get; init; }
    public DateOnly? StartedOn { get; init; }
    public DateOnly? FinishedOn { get; init; }
    /// <summary>
    /// From 0 to 100
    /// </summary>
    public required float Percentage { get; init; }
    public required int? EditionId { get; init; }
    public required int? Pages { get; init; }
}
