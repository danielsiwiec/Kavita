using Flurl.Http;
using Flurl.Http.Testing;
using Kavita.Common;
using Kavita.Services.BookSync;
using Kavita.Services.Goodreads;
using static Kavita.Services.Tests.Goodreads.GoodreadsWidget;

namespace Kavita.Services.Tests.Goodreads;

public sealed class GoodreadsShelfReaderTests : IDisposable
{
    private readonly HttpTest _httpTest = new();
    private readonly GoodreadsShelfReader _reader = new(new GoodreadsClient { MinInterval = TimeSpan.Zero });

    public void Dispose() => _httpTest.Dispose();

    [Fact]
    public async Task ReadsBooks()
    {
        Respond("to-read", new ShelvedBook("The Hitchhiker's Guide & \"More\" (Hitchhiker, #1)", "Douglas  Adams", 386162));
        Respond("currently-reading", new ShelvedBook("Wiedźmin", "Andrzej Sapkowski", 7));
        Respond("read", new ShelvedBook("Dune", "Frank Herbert", 44767458));

        var shelves = await _reader.Read(1);

        Assert.Empty(shelves.IncompleteShelves);
        Assert.Equal([
            (386162, "The Hitchhiker's Guide & \"More\" (Hitchhiker, #1)", "Douglas Adams", TrackedBook.WantToRead),
            (7, "Wiedźmin", "Andrzej Sapkowski", TrackedBook.CurrentlyReading),
            (44767458, "Dune", "Frank Herbert", TrackedBook.Read)
        ], shelves.Books.Select(b => (b.BookId, b.Title, b.Authors.Single(), b.Status)));
    }

    [Fact]
    public async Task ReadsBooksWithoutACover()
    {
        Respond("to-read", new ShelvedBook("Dune", "Frank Herbert", null, 8_123_456_789), new ShelvedBook("Vicious", "V.E. Schwab", null, 8_123_456_790));
        RespondEmpty("currently-reading", "read");

        var shelves = await _reader.Read(1);

        Assert.Equal(["Dune", "Vicious"], shelves.Books.Select(b => b.Title));
        Assert.Equal(2, shelves.Books.Select(b => b.BookId).Distinct().Count());
        Assert.All(shelves.Books, b => Assert.True(b.BookId < 0));
    }

    [Fact]
    public async Task ReadsUnicodeEscapes()
    {
        var script = Script([new ShelvedBook("Cafe", "Someone", 1)]).Replace("Cafe", "Caf\\u00e9");
        _httpTest.ForCallsTo("*").WithQueryParam("shelf", "to-read").RespondWith(script);
        RespondEmpty("currently-reading", "read");

        Assert.Equal("Café", Assert.Single((await _reader.Read(1)).Books).Title);
    }

    [Fact]
    public async Task RequestsBothEndsOfEveryShelf_WithANewWidgetIdEachTime()
    {
        RespondEmpty("to-read", "currently-reading", "read");

        await _reader.Read(12345678);

        _httpTest.ShouldHaveCalled("https://www.goodreads.com/review/custom_widget/12345678*").WithHeader("User-Agent", "Kavita").Times(6);
        Assert.Equal(["to-read d", "to-read a", "currently-reading d", "currently-reading a", "read d", "read a"],
            _httpTest.CallLog.Select(c => $"{Param(c, "shelf")} {Param(c, "order")}"));
        Assert.Equal(6, _httpTest.CallLog.Select(c => Param(c, "widget_id")).Distinct().Count());
    }

    [Fact]
    public async Task LongShelf_IsComplete_WhenTheEndsOverlap()
    {
        RespondWithEnds("to-read", [Numbered(3), Numbered(2)], [Numbered(1), Numbered(2)]);
        RespondEmpty("currently-reading", "read");

        var shelves = await _reader.Read(1);

        Assert.True(shelves.IsComplete(TrackedBook.WantToRead));
        Assert.Equal([3, 2, 1], shelves.Books.Select(b => b.BookId));
    }

    [Fact]
    public async Task LongShelf_IsIncomplete_WhenTheEndsDoNotMeet()
    {
        RespondWithEnds("to-read", [Numbered(9), Numbered(8)], [Numbered(1), Numbered(2)]);
        RespondEmpty("currently-reading", "read");

        var shelves = await _reader.Read(1);

        Assert.False(shelves.IsComplete(TrackedBook.WantToRead));
        Assert.True(shelves.IsComplete(TrackedBook.Read));
        Assert.Equal([9, 8, 1, 2], shelves.Books.Select(b => b.BookId));
    }

    [Fact]
    public async Task IsIncomplete_WhenGoodreadsIgnoresTheOrder()
    {
        RespondWithEnds("to-read", [Numbered(9), Numbered(8)], [Numbered(9), Numbered(8)]);
        RespondEmpty("currently-reading", "read");

        Assert.False((await _reader.Read(1)).IsComplete(TrackedBook.WantToRead));
    }

    [Fact]
    public async Task IsIncomplete_WhenABookCannotBeRead()
    {
        Respond("to-read", Numbered(1), new ShelvedBook("", "Someone", 2), Numbered(3));
        RespondEmpty("currently-reading", "read");

        var shelves = await _reader.Read(1);

        Assert.False(shelves.IsComplete(TrackedBook.WantToRead));
        Assert.Equal(2, shelves.Books.Count);
    }

    [Fact]
    public async Task Throws_WhenGoodreadsReturnsAnotherShelf()
    {
        _httpTest.RespondWith(Script([Numbered(1)], "read"));

        await Assert.ThrowsAsync<KavitaException>(() => _reader.Read(1));
    }

    [Fact]
    public async Task Throws_WhenTheProfileIsNotPublic()
    {
        _httpTest.RespondWith(NoShelf);

        await Assert.ThrowsAsync<KavitaException>(() => _reader.Read(1));
        Assert.False(await _reader.IsPublic(1));
    }

    [Fact]
    public async Task Throws_WhenGoodreadsAsksForABrowser()
    {
        _httpTest.RespondWith(string.Empty, 202);

        await Assert.ThrowsAsync<GoodreadsBotCheckException>(() => _reader.Read(1));
        await Assert.ThrowsAsync<GoodreadsBotCheckException>(() => _reader.IsPublic(1));
    }

    [Fact]
    public async Task Throws_WhenGoodreadsFails()
    {
        _httpTest.RespondWith("nope", 503);

        await Assert.ThrowsAsync<FlurlHttpException>(() => _reader.Read(1));
    }

    private static ShelvedBook Numbered(int id) => new($"Book {id}", "Someone", id);

    private static string? Param(FlurlCall call, string name) => call.Request.Url.QueryParams.FirstOrDefault(name)?.ToString();

    private void Respond(string shelf, params ShelvedBook[] books) => RespondWithEnds(shelf, books, Enumerable.Reverse(books).ToArray());

    private void RespondEmpty(params string[] shelves)
    {
        foreach (var shelf in shelves) Respond(shelf);
    }

    private void RespondWithEnds(string shelf, ShelvedBook[] newest, ShelvedBook[] oldest)
    {
        _httpTest.ForCallsTo("*").WithQueryParam("shelf", shelf).WithQueryParam("order", "d").RespondWith(Script(newest, shelf));
        _httpTest.ForCallsTo("*").WithQueryParam("shelf", shelf).WithQueryParam("order", "a").RespondWith(Script(oldest, shelf));
    }
}
