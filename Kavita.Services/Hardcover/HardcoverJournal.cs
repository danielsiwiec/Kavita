using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kavita.Common;
using Kavita.Services.BookSync;

namespace Kavita.Services.Hardcover;

/// <summary>
/// The quotes in the reading journal of the owner of the API key
/// </summary>
public sealed class HardcoverJournal(HardcoverClient client)
{
    private const int PageSize = 500;
    private const string QuoteEvent = "quote";
    private const string Source = "Kavita";
    /// <summary>
    /// For the user alone. The other choices are followers and everyone
    /// </summary>
    private const int Private = 3;
    private const string ReadPages = """
        query($bookIds: [Int!]!) {
          me { id user_books(where: {book_id: {_in: $bookIds}}) { book_id edition_id edition { pages } } }
          books(where: {id: {_in: $bookIds}}) { id pages }
        }
        """;
    private const string ReadPage = """
        query($userId: Int!, $after: bigint!, $limit: Int!) {
          reading_journals(where: {user_id: {_eq: $userId}, event: {_eq: "quote"}, id: {_gt: $after}}, order_by: {id: asc}, limit: $limit) {
            id book_id entry custom
          }
        }
        """;
    private const string AddOne = "mutation($quote: ReadingJournalCreateType!) { insert_reading_journal(object: $quote) { id errors } }";
    private const string ChangeOne = "mutation($id: Int!, $quote: ReadingJournalUpdateType!) { update_reading_journal(id: $id, object: $quote) { id errors } }";
    private const string RemoveOne = "mutation($id: Int!) { delete_reading_journal(id: $id) { id } }";

    /// <returns>The editions the user has on the shelf, and the books themselves for the others</returns>
    public async Task<JournalBooks> ReadBooks(string apiKey, IEnumerable<int> bookIds, CancellationToken ct = default)
    {
        var data = await client.Query(apiKey, ReadPages, new { bookIds }, ct);
        var user = data.GetList("me").FirstOrDefault();
        if (user.GetNumber("id") == 0) throw new KavitaException("Hardcover did not say whose journal it is");

        var books = data.GetList("books").ToDictionary(b => b.GetNumber("id"), b => new JournalBook(null, NullIfZero(b.GetNumber("pages"))));
        foreach (var entry in user.GetList("user_books"))
        {
            var bookId = entry.GetNumber("book_id");
            var pages = entry.TryGet("edition", out var edition) ? NullIfZero(edition.GetNumber("pages")) : null;
            books[bookId] = new JournalBook(NullIfZero(entry.GetNumber("edition_id")), pages ?? books.GetValueOrDefault(bookId)?.Pages);
        }

        return new JournalBooks(user.GetNumber("id"), books);
    }

    public async Task<List<JournalQuote>> ReadQuotes(string apiKey, int userId, CancellationToken ct = default)
    {
        var quotes = new List<JournalQuote>();
        while (true)
        {
            var after = quotes.Count > 0 ? quotes[^1].Id : 0;
            var data = await client.Query(apiKey, ReadPage, new { userId, after, limit = PageSize }, ct);
            var page = data.GetList("reading_journals").Select(ToQuote).ToList();
            quotes.AddRange(page);
            // Only an empty page is surely the last. Hardcover may answer with fewer than asked for
            if (page.Count == 0) return quotes;
        }
    }

    /// <returns>The Id of the new quote</returns>
    public Task<int> Add(string apiKey, NewQuote quote, CancellationToken ct = default)
    {
        var values = new
        {
            book_id = quote.BookId,
            edition_id = quote.Book?.EditionId,
            @event = QuoteEvent,
            entry = quote.Entry,
            action_at = quote.Day,
            privacy_setting_id = Private,
            tags = Array.Empty<object>(),
            metadata = GetMetadata(quote),
            // Hardcover drops this from the metadata, where it only keeps the position
            custom = new { source = Source }
        };

        return Change(apiKey, AddOne, "insert_reading_journal", new { quote = values }, ct);
    }

    /// <summary>
    /// Only the text, so the user can choose who may see the quote
    /// </summary>
    public Task Update(string apiKey, int id, string entry, CancellationToken ct = default)
    {
        return Change(apiKey, ChangeOne, "update_reading_journal", new { id, quote = new { entry } }, ct);
    }

    public Task Remove(string apiKey, int id, CancellationToken ct = default)
    {
        return Change(apiKey, RemoveOne, "delete_reading_journal", new { id }, ct);
    }

    private static Dictionary<string, object> GetMetadata(NewQuote quote)
    {
        var metadata = new Dictionary<string, object>();
        if (quote.Percentage is { } percentage)
        {
            metadata["position"] = quote.Book?.Pages is { } pages
                ? new { type = "pages", value = Math.Max((int) MathF.Round(pages * percentage / 100), 1), possible = pages, percent = percentage }
                : new { type = "percent", value = (int) MathF.Round(percentage), possible = 100, percent = percentage };
        }

        return metadata;
    }

    /// <summary>
    /// Hardcover answers a refused change like any other, only with errors in it
    /// </summary>
    private async Task<int> Change(string apiKey, string mutation, string name, object variables, CancellationToken ct)
    {
        var data = await client.Query(apiKey, mutation, variables, ct);
        data.TryGet(name, out var result);
        var id = result.GetNumber("id");
        if (id == 0) throw new KavitaException($"Hardcover refused {name}: {result.GetText("errors")}");

        return id;
    }

    private static JournalQuote ToQuote(JsonElement quote)
    {
        quote.TryGet("custom", out var custom);

        return new JournalQuote(quote.GetNumber("id"), quote.GetNumber("book_id"), quote.GetText("entry"), custom.GetText("source") == Source);
    }

    private static int? NullIfZero(int number) => number > 0 ? number : null;
}

/// <param name="UserId">On Hardcover</param>
/// <param name="ById"></param>
public sealed record JournalBooks(int UserId, Dictionary<int, JournalBook> ById);

/// <param name="EditionId">Null when the book is not on the shelf</param>
/// <param name="Pages">Null when nobody knows</param>
public sealed record JournalBook(int? EditionId, int? Pages);

/// <param name="Id"></param>
/// <param name="BookId"></param>
/// <param name="Entry"></param>
/// <param name="IsFromKavita">Otherwise the user wrote it on Hardcover</param>
public sealed record JournalQuote(int Id, int BookId, string Entry, bool IsFromKavita);

public sealed record NewQuote
{
    public required int BookId { get; init; }
    public required JournalBook? Book { get; init; }
    public required string Entry { get; init; }
    public required DateOnly Day { get; init; }
    /// <summary>
    /// How far into the book it is, from 0 to 100. Null when that is not known
    /// </summary>
    public required float? Percentage { get; init; }
}
