using Kavita.Models.DTOs.Goodreads;
using Kavita.Services.Goodreads;

namespace Kavita.Services.Tests.Goodreads;

public sealed class GoodreadsImportFileTests
{
    private const string Header = "Title,Author,ISBN,ISBN13,Date Read,Date Added,Bookshelves,Exclusive Shelf\r\n";
    private static readonly DateOnly Today = new(2026, 12, 28);

    [Fact]
    public void HasTheShelfAndDatesOfEveryBook()
    {
        var file = GoodreadsImportFile.Create([
            Change(GoodreadsChangeKind.Read, "Vicious", "9780765335340", new DateOnly(2026, 11, 3)),
            Change(GoodreadsChangeKind.Read, "Nexus", "9780593734223"),
            Change(GoodreadsChangeKind.CurrentlyReading, "The Institute", "1982110562"),
            Change(GoodreadsChangeKind.WantToRead, "Hyperion", "9780553283686")
        ], Today);

        Assert.Equal(Header
            + "Vicious,Someone,,9780765335340,2026/11/03,2026/12/28,read,read\r\n"
            + "Nexus,Someone,,9780593734223,,2026/12/28,read,read\r\n"
            + "The Institute,Someone,1982110562,,,2026/12/28,currently-reading,currently-reading\r\n"
            + "Hyperion,Someone,,9780553283686,,2026/12/28,to-read,to-read\r\n", file);
    }

    [Fact]
    public void QuotesTitles()
    {
        var file = GoodreadsImportFile.Create([Change(GoodreadsChangeKind.Read, "The \"Good\", the Bad", "9780765335340")], Today);

        Assert.Contains("\r\n\"The \"\"Good\"\", the Bad\",Someone,", file);
    }

    [Fact]
    public void LeavesOutWhatGoodreadsCannotImport()
    {
        var file = GoodreadsImportFile.Create([Change(GoodreadsChangeKind.Read, "Vicious", null), Change(GoodreadsChangeKind.Remove, "Nexus", "9780593734223")], Today);

        Assert.Equal(Header, file);
    }

    private static GoodreadsChangeDto Change(GoodreadsChangeKind kind, string title, string? isbn, DateOnly? finishedOn = null)
    {
        return new GoodreadsChangeDto { BookId = 1, Kind = kind, Title = title, Author = "Someone", Url = "https://www.goodreads.com/book/show/1", Isbn = isbn, FinishedOn = finishedOn };
    }
}
