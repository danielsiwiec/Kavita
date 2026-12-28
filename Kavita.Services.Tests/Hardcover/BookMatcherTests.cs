using Kavita.Models.DTOs.Hardcover;
using Kavita.Services.Hardcover;

namespace Kavita.Services.Tests.Hardcover;

public class BookMatcherTests
{
    [Theory]
    [InlineData("Vicious", "V.E. Schwab", "Vicious", "V. E. Schwab")]
    [InlineData("Leviathan Wakes (The Expanse, #1)", "James S.A. Corey", "Leviathan Wakes", "James S. A. Corey")]
    [InlineData("The Poppy War", "R.F. Kuang", "Poppy War", "R. F. Kuang")]
    [InlineData("Nexus: A Brief History of Information Networks", "Yuval Noah Harari", "Nexus", "Yuval Noah Harari")]
    [InlineData("You Like It Darker", "Stephen King", "You Like It Darker: Stories", "Stephen King")]
    [InlineData("Outlive: The Science & Art of Longevity", "Peter Attia", "Outlive: The Science and Art of Longevity", "Peter Attia")]
    [InlineData("Solaris", "Stanisław Lem", "Solaris", "Stanislaw Lem")]
    [InlineData("Nagroda", "Ivo Andric", "Nagroda", "Ivo Andrić")]
    [InlineData("Why We Can't Wait", "Martin Luther King Jr.", "Why We Can't Wait", "King, Martin Luther")]
    [InlineData("11/22/63", "Stephen King", "11/22/63", "Stephen King")]
    [InlineData("Homo Deus: A History of Tomorrow", "Yuval Noah Harari", "Homo Deus: A Brief History of Tomorrow", "Yuval Noah Harari")]
    [InlineData("Chip War: The Fight for the World's Most Critical Technology", "Chris Miller", "Chip War: The Quest to Dominate the World's Most Critical Technology", "Chris Miller")]
    [InlineData("How to Do the Work: Recognize Your Patterns, Heal from Your Past, and Create Your Self", "Nicole LePera", "How to Do the Work: Recognise Your Patterns, Heal From Your Past, and Create Your Self", "Nicole Lepera")]
    [InlineData("Why Startups Fail: A New Roadmap for Entrepreneurial Success", "Tom Eisenmann", "Why Startups Fail: A New Roadmap for Entrepreneurial Success: A New Roadmap for Entrepreneurial Success", "Tom Eisenmann")]
    [InlineData("It's OK to Be Angry About Capitalism", "Bernie Sanders", "It's OK to Be Angry About Capitalism", "Senator Bernie Sanders")]
    [InlineData("Meditations", "Marcus Aurelius", "Meditations", "Emperor of Rome Marcus Aurelius")]
    [InlineData("Vicious", "Victoria Schwab", "Vicious", "V. E. Schwab")]
    [InlineData("The Republic", "Plato", "The Republic", "Plato")]
    [InlineData("Hunters of Dune (Dune Chronicles, #7)", "Brian Herbert", "Hunters of Dune", "Herbert Brian")]
    [InlineData("Hunters of Dune", "Kevin J. Anderson", "Hunters of Dune", "J Anderson Kevin")]
    [InlineData("Kotlin in Action", "Svetlana Isakova", "Kotlin in Action", "Dmitry Jemerov and Svetlana Isakova")]
    [InlineData("Design Patterns Explained", "James R. Trott", "Design Patterns Explained", "James R. Trott (Ripped by Someone)")]
    [InlineData("The Three-Body Problem", "Liu Cixin", "The Three-Body Problem", "Cixin Liu")]
    [InlineData("Crime and Punishment", "Fyodor Dostoevsky", "Crime and Punishment", "Fyodor Dostoyevsky")]
    [InlineData("The Pragmatic Programmer: From Journeyman to Master", "Andrew Hunt", "Pragmatic Programmer, The: From Journeyman to Master (for Someone)", "Andrew Hunt")]
    [InlineData("The Color of Magic (Discworld, #1)", "Terry Pratchett", "The Colour of Magic", "Terry Pratchett")]
    [InlineData("The Two Towers (The Lord of the Rings, #2)", "J.R.R. Tolkien", "The Lord of the Rings: The Two Towers", "J. R. R. Tolkien")]
    [InlineData("House Atreides (Prelude to Dune, #1)", "Brian Herbert", "Dune: House Atreides", "Brian Herbert")]
    [InlineData("Dune Messiah", "Frank Herbert", "Dune 02 - Dune Messiah", "Frank Herbert")]
    [InlineData("Darwin's Watch: The Science of Discworld III", "Terry Pratchett", "The Science of Discworld III: Darwin's Watch", "Terry Pratchett")]
    [InlineData("What If? Serious Scientific Answers to Absurd Hypothetical Questions", "Randall Munroe", "What If?", "Randall Munroe")]
    [InlineData("Building Microservices: Designing Fine-Grained Systems", "Sam Newman", "Building Microservices, 2nd Edition", "Sam Newman")]
    [InlineData("Star of the North: A Novel", "D.B. John", "Star of the North: A Thriller", "D. B. John")]
    [InlineData("The 4-Hour Workweek", "Timothy Ferriss", "The 4-Hour Workweek , Escape the 9-5, Live Anywhere and Join the New Rich", "Timothy Ferriss")]
    [InlineData("Foundation (Foundation, #1)", "Isaac Asimov", "Foundation 1 - Foundation", "Isaac Asimov")]
    [InlineData("Wool Omnibus (Silo, #1)", "Hugh Howey", "Wool Omnibus Edition (Wool 1 - 5)", "Hugh Howey")]
    [InlineData("Growing Object-Oriented Software, Guided by Tests (Addison-Wesley Signature Series (Beck))", "Steve Freeman", "Growing Object-Oriented Software, Guided by Tests", "Steve Freeman")]
    [InlineData("Clean Code: A Handbook of Agile Software Craftsmanship", "Robert C. Martin", "Clean Code a Handbook of Agile Software Cr", "Robert C. Martin")]
    [InlineData("Eat, Pray, Love", "Elizabeth Gilbert", "Eat, Pray, Love: One Woman's Search for Everything", "Elizabeth Gilbert")]
    [InlineData("Преступление и наказание", "Фёдор Достоевский", "Преступление и наказание", "Фёдор Достоевский")]
    public void MatchesByTitleAndAuthor(string shelfTitle, string shelfAuthor, string title, string author)
    {
        Assert.NotNull(Match(Wanted(shelfTitle, shelfAuthor), Book(1, "Some Series", title, author), Book(1, "Some Series", "Other", author)));
    }

    [Theory]
    [InlineData("Dune: The Lady of Caladan", "Brian Herbert", "Dune", "Frank Herbert")]
    [InlineData("Dune: House Atreides", "Brian Herbert", "Dune: House Harkonnen", "Brian Herbert")]
    [InlineData("The Institute", "Someone Else", "The Institute", "Stephen King")]
    [InlineData("It", "Stephen King", "The Institute", "Stephen King")]
    [InlineData("The Middle Passage: From Misery to Meaning in Midlife", "James Hollis", "The Middle Passage", "V. S. Naipaul")]
    [InlineData("Sapiens: A Graphic History, The Birth of Humankind", "Yuval Noah Harari", "Sapiens: A Brief History of Humankind", "Yuval Noah Harari")]
    [InlineData("Saga: The Complete Collected Edition, Volume 1", "Brian K. Vaughan", "Saga: The Complete Collected Edition, Volume 2", "Brian K. Vaughan")]
    [InlineData("Saga: Book One of the Complete Collected Edition", "Brian K. Vaughan", "Saga: Book Two of the Complete Collected Edition", "Brian K. Vaughan")]
    [InlineData("The Shining", "Stephen King", "The Shining", "Tabitha King")]
    [InlineData("The Complete Sandman Collection 2", "Neil Gaiman", "The Complete Sandman Collection", "Neil Gaiman")]
    [InlineData("Harry Potter and the Goblet of Fire", "J.K. Rowling", "Harry Potter and the Cursed Child", "J. K. Rowling")]
    [InlineData("Metro 2034", "Dmitry Glukhovsky", "Metro 2033", "Dmitry Glukhovsky")]
    [InlineData("What If? 2: Additional Serious Scientific Answers", "Randall Munroe", "What If?", "Randall Munroe")]
    [InlineData("Saga", "Brian K. Vaughan", "Saga: Volume 2", "Brian K. Vaughan")]
    [InlineData("The Science of Discworld II: The Globe", "Terry Pratchett", "The Science of Discworld III: Darwin's Watch", "Terry Pratchett")]
    [InlineData("Dune", "Frank Herbert", "Dune", "Herbert George Wells")]
    [InlineData("???", "Stephen King", "!!!", "Stephen King")]
    [InlineData("The Institute", null, "The Institute", "Stephen King")]
    public void DoesNotMatchAnotherBook(string shelfTitle, string? shelfAuthor, string title, string author)
    {
        Assert.Null(Match(Wanted(shelfTitle, shelfAuthor), Book(1, title, title, author)));
    }

    [Fact]
    public void DoesNotMatchTheNameOfASeries()
    {
        var shelfBook = Wanted("The Hunger Games", "Suzanne Collins");
        var sunrise = Book(1, "The Hunger Games", "Sunrise on the Reaping (A Hunger Games Novel) (The Hunger Games)", "Suzanne Collins");
        var mockingjay = Book(1, "The Hunger Games", "Mockingjay", "Suzanne Collins");

        Assert.Null(Match(shelfBook, sunrise));
        Assert.Null(Match(shelfBook, sunrise, mockingjay));
    }

    [Fact]
    public void UsesTheSeriesName_WhenTheOnlyBookHasNoTitle()
    {
        var shelfBook = Wanted("The Institute", "Stephen King");
        var untitled = Book(1, "The Institute", "", "Stephen King");

        Assert.NotNull(Match(shelfBook, untitled));
        Assert.Null(Match(shelfBook, untitled, untitled));
    }

    [Fact]
    public void PrefersTheSameSubtitle()
    {
        var match = Match(Wanted("Dune: House Atreides", "Brian Herbert"),
            Book(1, "Dune", "Dune", "Brian Herbert"),
            Book(2, "House Trilogy", "Dune: House Atreides", "Brian Herbert"));

        Assert.Equal(2, match?.SeriesId);
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData(null)]
    public void MatchesABookWithoutAuthorByItsFullTitle(string? author)
    {
        var library = Book(1, "one-hundred-years-of-solitude", "one-hundred-years-of-solitude", author);

        Assert.NotNull(Match(Wanted("One Hundred Years of Solitude", "Gabriel García Márquez"), library));
        Assert.Null(Match(Wanted("One Hundred Years of Solitude: A Study", "Someone"), library));
    }

    [Theory]
    [InlineData("Stephen King - Holly")]
    [InlineData("Holly - Stephen King")]
    public void ReadsTheAuthorFromTheTitle_WhenThereIsNone(string title)
    {
        Assert.NotNull(Match(Wanted("Holly", "Stephen King"), Book(1, title, title, "Unknown")));
        Assert.Null(Match(Wanted("Holly", "Someone Else"), Book(1, title, title, "Unknown")));
    }

    [Fact]
    public void PutsScatteredNamesTogether()
    {
        var library = Book(1, "The Long Earth", "The Long Earth", null) with { Authors = ["Baxter", "Stephen", "Pratchett", "Terry"] };

        Assert.NotNull(Match(Wanted("The Long Earth (The Long Earth, #1)", "Terry Pratchett"), library));
        Assert.Null(Match(Wanted("The Long Earth", "Terry Brooks"), library));
    }

    [Fact]
    public void DoesNotTakeALaterBookForTheFirst()
    {
        var shelfBook = Wanted("The Hunger Games (The Hunger Games, #1)", "Suzanne Collins");
        var catchingFire = Book(1, "The Hunger Games", "The Hunger Games: Catching Fire", "Suzanne Collins");

        Assert.Null(Match(shelfBook, catchingFire));
        Assert.Equal("The Hunger Games", Match(shelfBook, catchingFire, Book(1, "The Hunger Games", "The Hunger Games", "Suzanne Collins"))?.Title);
    }

    [Fact]
    public void GivesUp_WhenSeveralBooksFit()
    {
        var shelfBook = Wanted("Dune", "Brian Herbert");

        Assert.Null(Match(shelfBook, Book(1, "A", "Dune: House Atreides", "Brian Herbert"), Book(2, "B", "Dune: House Harkonnen", "Brian Herbert")));
    }

    [Fact]
    public void AcceptsSeveralCopiesOfABook()
    {
        var shelfBook = Wanted("Nexus: A Brief History of Information Networks", "Yuval Noah Harari");

        Assert.Equal(1, Match(shelfBook, Book(1, "Nexus", "Nexus", "Yuval Noah Harari"), Book(2, "Nexus Epub", "Nexus: A History of Information Networks", "Yuval Noah Harari"))?.SeriesId);
    }

    [Fact]
    public void DoesNotMatchMagazines()
    {
        var match = Match(Wanted("The Atlantic", "Someone"),
            Book(1, "The Atlantic", "The Atlantic", null),
            Book(1, "The Atlantic", "The Atlantic - 2025-10-01", null));

        Assert.Null(match);
    }

    private sealed record WantedBook(string Title, string? Author);

    private static WantedBook Wanted(string title, string? author) => new(title, author);

    private static LibraryBookDto? Match(WantedBook shelfBook, params LibraryBookDto[] library)
    {
        return new BookMatcher(library).Match(shelfBook.Title, shelfBook.Author == null ? [] : [shelfBook.Author]);
    }

    private static LibraryBookDto Book(int seriesId, string seriesName, string title, string? author)
    {
        return new LibraryBookDto
        {
            SeriesId = seriesId,
            SeriesName = seriesName,
            Title = title,
            Authors = author == null ? [] : [author]
        };
    }
}
