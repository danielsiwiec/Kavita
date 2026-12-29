using Flurl.Http.Testing;
using Kavita.Common;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Services.BookSync;
using Kavita.Services.Goodreads;
using Microsoft.Extensions.Logging;
using NSubstitute;
using static Kavita.Services.Tests.Goodreads.GoodreadsPages;

namespace Kavita.Services.Tests.Goodreads;

public sealed class GoodreadsBookFinderTests : IDisposable
{
    private static readonly Book ZeroToOne = new(18050143, "Zero to One: Notes on Startups, or How to Build the Future", "Peter Thiel", 4.13, 428216, "9780804139298",
        ["Business", "Nonfiction", "Entrepreneurship"]);

    private readonly HttpTest _httpTest = new();
    private readonly GoodreadsBookFinder _finder = new(new GoodreadsClient { MinInterval = TimeSpan.Zero, PauseAfterFailure = TimeSpan.Zero }, Substitute.For<ILogger<GoodreadsBookFinder>>());

    public void Dispose() => _httpTest.Dispose();

    [Fact]
    public async Task ReadsThePage_WhenTheIdIsKnown()
    {
        RespondWithPage(ZeroToOne);

        var found = await _finder.Find(LibraryBook("Zero to One", "Peter Thiel"), 18050143, true);

        Assert.NotNull(found);
        Assert.Equal((18050143, 4.13f, 428216, "9780804139298", false), (found.Id, found.Rating, found.Readers, found.Isbn, found.IsPartial));
        Assert.StartsWith("18050143-zero-to-one", found.Slug);
        Assert.Equal(["Business", "Nonfiction", "Entrepreneurship"], found.Genres.OrderByDescending(g => g.Votes).Select(g => g.Name));
        Assert.All(found.Genres, g => Assert.True(g.Votes > 1));
        Assert.Single(_httpTest.CallLog);
    }

    [Fact]
    public async Task SearchesTheTitle_AndThenReadsThePage()
    {
        RespondWithSearch("*", ZeroToOne);
        RespondWithPage(ZeroToOne);

        var found = await _finder.Find(LibraryBook("Zero to One", "Peter Thiel"), null, true);

        Assert.Equal((18050143, false, 3), (found!.Id, found.IsPartial, found.Genres.Count));
        _httpTest.ShouldHaveCalled("*/book/auto_complete*").WithQueryParam("format", "json").WithQueryParam("q", "Zero to One").Times(1);
    }

    [Fact]
    public async Task DoesNotReadThePage_WhenTheSearchKnowsEnough()
    {
        RespondWithSearch("*", ZeroToOne);

        var found = await _finder.Find(LibraryBook("Zero to One", "Peter Thiel"), 18050143, false);

        Assert.Equal((18050143, 4.13f, true), (found!.Id, found.Rating, found.IsPartial));
        Assert.StartsWith("18050143-zero-to-one", found.Slug);
        _httpTest.ShouldNotHaveCalled("*/book/show/*");
    }

    [Fact]
    public async Task IgnoresTheIdOfAnotherBook()
    {
        RespondWithPage(new Book(5, "Cooking for Two", "Somebody"));
        RespondWithSearch("*", ZeroToOne);
        RespondWithPage(ZeroToOne);

        Assert.Equal(18050143, (await _finder.Find(LibraryBook("Zero to One", "Peter Thiel"), 5, true))!.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TrustsTheId_WhenTheSearchFindsNothing(bool withPage)
    {
        RespondWithPage(new Book(5, "Der Prozess", "Franz Kafka"));
        RespondWithSearch("*");

        Assert.Equal(5, (await _finder.Find(LibraryBook("The Trial", "Franz Kafka"), 5, withPage))!.Id);
    }

    [Fact]
    public async Task SearchesTheIsbnFirst()
    {
        RespondWithSearch("9780804139298", ZeroToOne with { Author = "Blake Masters" });

        Assert.Equal(18050143, (await _finder.Find(LibraryBook("Zero to One", "Peter Thiel", "9780804139298"), null, false))!.Id);
    }

    [Fact]
    public async Task SearchesTheTitle_WhenTheIsbnIsWrongOrFails()
    {
        _httpTest.ForCallsTo("*").WithQueryParam("q", "1111111111111").RespondWith("oops", 500);
        RespondWithSearch("2222222222222", new Book(5, "Cooking for Two", "Somebody"));
        RespondWithSearch("Zero to One", ZeroToOne);

        Assert.Equal(18050143, (await _finder.Find(LibraryBook("Zero to One", "Peter Thiel", "1111111111111"), null, false))!.Id);
        Assert.Equal(18050143, (await _finder.Find(LibraryBook("Zero to One", "Peter Thiel", "2222222222222"), null, false))!.Id);
    }

    [Fact]
    public async Task PicksTheBookMostPeopleRated()
    {
        RespondWithSearch("*", ZeroToOne with { Id = 7, Ratings = 12 }, ZeroToOne, new Book(8, "Summary of Zero to One", "Somebody Else", Ratings: 900000));

        Assert.Equal(18050143, (await _finder.Find(LibraryBook("Zero to One", "Peter Thiel"), null, false))!.Id);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(2, null)]
    [InlineData(3, 4.13f)]
    public async Task IgnoresTheAverageOfHardlyAnyRatings(int ratings, float? expected)
    {
        RespondWithSearch("*", ZeroToOne with { Ratings = ratings });
        RespondWithPage(ZeroToOne with { Ratings = ratings });

        Assert.Equal(expected, (await _finder.Find(LibraryBook("Zero to One", "Peter Thiel"), null, false))!.Rating);
        Assert.Equal(expected, (await _finder.Find(LibraryBook("Zero to One", "Peter Thiel"), null, true))!.Rating);
    }

    [Fact]
    public async Task ReturnsNothing_ForABookThatIsNotThere()
    {
        _httpTest.ForCallsTo("*/book/show/*").RespondWith("gone", 404);
        RespondWithSearch("*", new Book(8, "Something Else", "Somebody Else"));

        Assert.Null(await _finder.Find(LibraryBook("Zero to One", "Peter Thiel"), 5, true));
        Assert.False(_finder.HasGivenUpOnPages);
    }

    [Theory]
    [InlineData(202, "", 1)]
    [InlineData(200, "<html>Something else</html>", 3)]
    [InlineData(503, "nope", 3)]
    public async Task MakesDoWithTheSearch_WhenGoodreadsHidesItsPages(int status, string page, int attempts)
    {
        _httpTest.ForCallsTo("*/book/show/*").RespondWith(page, status);
        RespondWithSearch("*", ZeroToOne);

        // A wrong Id makes every book try two pages
        for (var i = 0; i < 5; i++)
        {
            var found = await _finder.Find(LibraryBook("Zero to One", "Peter Thiel"), i + 1, true);
            Assert.Equal((18050143, 4.13f, true, 0), (found!.Id, found.Rating, found.IsPartial, found.Genres.Count));
        }

        Assert.True(_finder.HasGivenUpOnPages);
        _httpTest.ShouldHaveCalled("*/book/show/*").Times(attempts);
    }

    [Fact]
    public async Task AsksOnceForAPageThatFails_AndGoesOnWithTheNext()
    {
        _httpTest.ForCallsTo("*/book/show/18050143").RespondWith("nope", 503);
        RespondWithPage(new Book(5, "Vicious", "V. E. Schwab", Genres: ["Fantasy"]));
        RespondWithSearch("*", ZeroToOne);

        Assert.True((await _finder.Find(LibraryBook("Zero to One", "Peter Thiel"), 18050143, true))!.IsPartial);
        Assert.False((await _finder.Find(LibraryBook("Vicious", "V. E. Schwab"), 5, true))!.IsPartial);

        _httpTest.ShouldHaveCalled("*/book/show/18050143").Times(1);
        Assert.False(_finder.HasGivenUpOnPages);
    }

    [Fact]
    public async Task Fails_WhenOnlyAHiddenPageCouldTell()
    {
        _httpTest.ForCallsTo("*/book/show/*").RespondWith(string.Empty, 202);
        RespondWithSearch("*");

        await Assert.ThrowsAnyAsync<KavitaException>(() => _finder.Find(LibraryBook("The Trial", "Franz Kafka"), 5, true));
    }

    [Theory]
    [InlineData(202, "")]
    [InlineData(200, "<html></html>")]
    [InlineData(200, "{}")]
    public async Task Fails_WhenTheSearchDoesNotAnswer(int status, string body)
    {
        _httpTest.RespondWith(body, status);

        await Assert.ThrowsAnyAsync<KavitaException>(() => _finder.Find(LibraryBook("Zero to One", "Peter Thiel"), null, false));
    }

    private static LibraryBookDto LibraryBook(string title, string author, string? isbn = null)
    {
        return new LibraryBookDto { SeriesId = 1, SeriesName = title, ChapterId = 1, Title = title, Isbn = isbn ?? string.Empty, WebLinks = string.Empty, Authors = [author] };
    }

    private void RespondWithSearch(string query, params Book[] books) => _httpTest.ForCallsTo("*/book/auto_complete*").WithQueryParam("q", query).RespondWith(Search(books));

    private void RespondWithPage(Book book) => _httpTest.ForCallsTo($"*/book/show/{book.Id}").RespondWith(Page(book));
}
