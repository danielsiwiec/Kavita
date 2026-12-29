using Kavita.Services.Goodreads;

namespace Kavita.Services.Tests.Goodreads;

public class GoodreadsUserIdTests
{
    [Theory]
    [InlineData("12345678", 12345678)]
    [InlineData(" 12345678 ", 12345678)]
    [InlineData("12345678-some-reader", 12345678)]
    [InlineData("https://www.goodreads.com/user/show/12345678-some-reader", 12345678)]
    [InlineData("goodreads.com/user/show/12345678", 12345678)]
    [InlineData("https://www.goodreads.com/user/show/12345678?ref=nav", 12345678)]
    [InlineData("https://www.goodreads.com/review/list/12345678?shelf=to-read", 12345678)]
    [InlineData("https://www.goodreads.com/review/list/12345678-some-reader?shelf=to-read", 12345678)]
    [InlineData("https://www.goodreads.com/book/show/12345678", null)]
    [InlineData("https://www.goodreads.com/somereader", null)]
    [InlineData("12345678abc", null)]
    [InlineData("somereader", null)]
    [InlineData("0", null)]
    [InlineData("99999999999", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParsesTheNumber(string? value, int? expected)
    {
        Assert.Equal(expected, GoodreadsUserId.Parse(value));
    }
}
