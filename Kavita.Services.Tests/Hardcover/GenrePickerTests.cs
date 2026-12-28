using Kavita.Services.Hardcover;

namespace Kavita.Services.Tests.Hardcover;

public class GenrePickerTests
{
    [Theory]
    [InlineData("science-fiction", "Science Fiction")]
    [InlineData("Sci-Fi", "Science Fiction")]
    [InlineData("Thrillers", "Thriller")]
    [InlineData("Humour", "Humor")]
    [InlineData("[\"Horror\"", "Horror")]
    [InlineData("Fiction:Suspense", "Suspense")]
    [InlineData("Fiction, historical, general", "Historical")]
    public void MergesSpellings(string genre, string name)
    {
        HardcoverGenre[] usual = [new(name, 1)];

        Assert.Equal([name], Pick([new(genre, 1)], usual, usual));
    }

    [Fact]
    public void SplitsCombinedGenres()
    {
        Assert.Equal(["Suspense", "Mystery", "Thriller"], Pick([new("Thriller & Suspense", 2), new("Suspense", 2), new("Mystery", 3)]));
    }

    [Theory]
    [InlineData("General")]
    [InlineData("Non-Fiction")]
    [InlineData("")]
    [InlineData(" & ")]
    public void DropsWhatSaysNothing(string genre)
    {
        Assert.Empty(Pick([new(genre, 50)]));
    }

    [Fact]
    public void DropsWhatOneReaderPicked_UnlessOtherBooksHaveIt()
    {
        HardcoverGenre[] other = [new("Fantasy", 1)];

        Assert.Equal(["Horror", "Fantasy"], Pick([new("Horror", 2), new("air raid shelters", 1), new("Fantasy", 1)], other));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void KnowsGenresThatAreNewToTheLibrary(int votes)
    {
        HardcoverGenre[] fantasy = [new("Fantasy", 9)];

        Assert.Equal(["Cooking"], Pick([new("cooking", votes)], fantasy, fantasy));
    }

    [Fact]
    public void DoesNotGuessFromPartsOfWords()
    {
        HardcoverGenre[] other = [new("Programming", 5)];

        Assert.Equal(["Self-Help", "Twelve-Step Programs"], Pick([new("Self-Help", 3), new("Twelve-Step Programs", 2)], other));
    }

    [Fact]
    public void PicksTheThreeWithMostVotes()
    {
        Assert.Equal(["Horror", "Romance", "Fantasy"], Pick([new("Fantasy", 4), new("Romance", 5), new("Travel", 3), new("Horror", 6)]));
    }

    [Fact]
    public void PrefersWhatIsCommonInTheLibrary_WhenVotesAreTheSame()
    {
        HardcoverGenre[] other = [new("Thriller", 1), new("Suspense", 1)];

        Assert.Equal(["Thriller", "Suspense", "Mystery"], Pick([new("Mystery", 2), new("Suspense", 2), new("Thriller", 2), new("Zombies", 2)], other, other, [new("Thriller", 1), new("Mystery", 1)]));
    }

    [Fact]
    public void DropsWhatFewReadersPicked()
    {
        Assert.Equal(["Thriller"], Pick([new("Thriller", 90), new("Fantasy", 10)]));
    }

    [Fact]
    public void CountsEveryBookOfASeriesTheSame()
    {
        HardcoverGenre[] bestseller = [new("Fantasy", 1000)];
        HardcoverGenre[] sequel = [new("Horror", 2)];

        Assert.Equal(["Horror", "Fantasy"], CreatePicker(bestseller, sequel).Pick([bestseller, sequel, sequel, []]));
    }

    [Fact]
    public void CountsTwoCopiesOfABookOnce()
    {
        HardcoverBook copy = new(1, "a", "A", 1, null, [new("Horror", 2), new("Grisham", 1)]);
        HardcoverBook newerCopy = copy with { Genres = [new("Horror", 3), new("Grisham", 1), new("Drama", 2)] };

        var picker = new GenrePicker([copy, newerCopy]);

        Assert.Equal(["Horror"], picker.Pick([copy.Genres]));
        Assert.Equal(["Horror", "Drama"], picker.Pick([newerCopy.Genres]));
    }

    private static List<string> Pick(HardcoverGenre[] book, params HardcoverGenre[][] others) => CreatePicker([book, .. others]).Pick([book]);

    private static GenrePicker CreatePicker(params HardcoverGenre[][] books)
    {
        return new GenrePicker(books.Select((genres, i) => new HardcoverBook(i, "a", "A", 1, null, genres.ToList())));
    }
}
