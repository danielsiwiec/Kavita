using System.Text.Json;
using Flurl.Http;
using Flurl.Http.Testing;
using Kavita.Common;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Services.BookSync;
using Kavita.Services.Hardcover;

namespace Kavita.Services.Tests.Hardcover;

public sealed class HardcoverBookFinderTests : IDisposable
{
    private static readonly LibraryBookDto Vicious = Book(1, "Vicious", "V. E. Schwab") with { Isbn = "978-0-7653-3534-0" };
    private static readonly LibraryBookDto Nexus = Book(2, "Nexus", "Yuval Noah Harari") with { WebLinks = "https://www.goodreads.com/book/show/204927599" };

    private readonly HttpTest _hardcover = new();
    private readonly HardcoverBookFinder _finder = new(new HardcoverClient { MinInterval = TimeSpan.Zero });

    public void Dispose() => _hardcover.Dispose();

    [Fact]
    public async Task LooksUpManyBooksAtOnce()
    {
        Respond("books(where: {id", new { books = new[] { Found(7, "Hyperion") } });
        Respond("book_mappings(", new { book_mappings = new object[] { new { external_id = "204927599", book = Found(8, "Nexus") }, new { external_id = "5", book = (object?) null } } });
        Respond("editions(", new { editions = new[] { new { isbn_13 = "9780765335340", isbn_10 = (string?) null, book = Found(9, "Vicious") } } });
        var hyperion = Book(3, "Hyperion", "Dan Simmons");

        var found = await _finder.FindByNumber("key", [Vicious, Nexus, hyperion], b => b == hyperion ? 7 : null);

        Assert.Equal([(1, 9), (2, 8), (3, 7)], found.Select(f => (f.Key, f.Value.Id)).Order());
        _hardcover.ShouldHaveMadeACall().Times(3);
    }

    [Fact]
    public async Task AsksNothing_WhenNoBookHasANumber()
    {
        Assert.Empty(await _finder.FindByNumber("key", [Book(1, "Hyperion", "Dan Simmons")], _ => null));
        _hardcover.ShouldNotHaveMadeACall();
    }

    [Fact]
    public async Task IgnoresTheIsbnOfAnotherBook()
    {
        Respond("editions(", new { editions = new[] { new { isbn_13 = "9780765335340", isbn_10 = (string?) null, book = Found(9, "Baron Wenckheim's Homecoming") } } });

        Assert.Empty(await _finder.FindByNumber("key", [Vicious], _ => null));
    }

    /// <summary>
    /// Files are sometimes tagged with another book of the same author, and Hardcover has duplicates nobody uses
    /// </summary>
    [Theory]
    [InlineData("Clean Craftsmanship; Disciplines, Standards, and Ethics", "Clean Craftsmanship: Disciplines, Standards, and Ethics", true, true)]
    [InlineData("Clean Craftsmanship; Disciplines, Standards, and Ethics", "Clean Code: A Handbook of Agile Software Development", true, false)]
    [InlineData("Clean Craftsmanship; Disciplines, Standards, and Ethics", "Clean Craftsmanship: Disciplines, Standards, and Ethics", false, false)]
    public void DoubtsBooksWithAnotherTitleOrWithoutGenres(string title, string foundTitle, bool hasGenres, bool isCertain)
    {
        var found = new FoundBook(1, "a", foundTitle, 1, null, hasGenres ? [new FoundGenre("Computers", 1)] : []);

        Assert.Equal(isCertain, HardcoverBookFinder.IsCertain(Book(1, title, "Robert C. Martin"), found));
    }

    [Theory]
    [InlineData("Code Complete, Second Edition", "Code Complete Some Author")]
    [InlineData("The Art of Agile Development, 2nd ed.", "The Art of Agile Development Some Author")]
    [InlineData("Homo Deus: A Brief History of Tomorrow", "Homo Deus Some Author")]
    [InlineData("", "Series Some Author")]
    public async Task SearchesForTheMainTitleAndAuthor(string title, string searched)
    {
        RespondWithSearch();

        Assert.Null(await _finder.FindByTitle("key", Book(1, title, "Some Author") with { SeriesName = "Series" }));
        _hardcover.ShouldHaveMadeACall().WithRequestBody($"*\"text\":\"{searched}\"*");
    }

    [Fact]
    public async Task TakesTheFirstMatchWithGenres()
    {
        RespondWithSearch(
            Hit(1, "Summary of Nexus", "SpeedyReads", "Nonfiction"),
            Hit(2, "Nexus", "Ramez Naam", "Science Fiction"),
            Hit(3, "Nexus", "Yuval Noah Harari"),
            Hit(4, "Nexus: A Brief History of Information Networks", "Yuval Noah Harari", "History"));

        var found = await _finder.FindByTitle("key", Nexus);

        Assert.Equal((4, "slug-4", 4.12f), (found!.Id, found.Slug, found.Rating));
        Assert.Equal([new FoundGenre("History", 1)], found.Genres);
    }

    [Fact]
    public async Task TakesAMatchWithoutGenres_WhenThereIsNoOther()
    {
        RespondWithSearch(Hit(3, "Nexus", "Yuval Noah Harari"));

        Assert.Equal(3, (await _finder.FindByTitle("key", Nexus))?.Id);
    }

    [Theory]
    [InlineData("<html></html>", 200)]
    [InlineData("", 503)]
    [InlineData("""{"error":"invalid_token"}""", 401)]
    public async Task Throws_WhenHardcoverCannotBeRead(string body, int status)
    {
        _hardcover.RespondWith(body, status);

        await Assert.ThrowsAnyAsync<FlurlHttpException>(() => _finder.FindByTitle("key", Nexus));
    }

    [Fact]
    public async Task Throws_WhenHardcoverAnswersWithErrors()
    {
        _hardcover.RespondWith("""{"errors":[{"message":"field not found"}]}""");

        await Assert.ThrowsAsync<KavitaException>(() => _finder.FindByTitle("key", Nexus));
    }

    private static LibraryBookDto Book(int id, string title, string author) => new() { SeriesId = id, ChapterId = id, SeriesName = title, Title = title, Authors = [author] };

    private static object Found(int id, string title)
    {
        return new { id, slug = $"slug-{id}", title, users_count = 5, rating = 4.123, ratings_count = 20, cached_tags = new { Genre = new[] { new { tag = "Fiction", count = 2 } } } };
    }

    private static object Hit(int id, string title, string author, params string[] genres)
    {
        return new { document = new { id = $"{id}", slug = $"slug-{id}", title, users_count = 5, rating = 4.123, ratings_count = 20, author_names = new[] { author }, genres } };
    }

    private void RespondWithSearch(params object[] hits) => Respond("search(", new { search = new { results = new { hits } } });

    private void Respond(string query, object data) => _hardcover.ForCallsTo("*").WithRequestBody($"*{query}*").RespondWith(JsonSerializer.Serialize(new { data }));
}
