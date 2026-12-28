using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.Models.Builders;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Entities.User;
using Kavita.Services.Builders;
using Xunit;
using Xunit.Abstractions;

namespace Kavita.Database.Tests.Repositories;

/// <summary>
/// The ratings shown on tiles belong to the user who looks at them
/// </summary>
public class TileRatingTests(ITestOutputHelper outputHelper) : AbstractDbTest(outputHelper)
{
    [Fact]
    public async Task RecentlyUpdatedSeriesHaveTheRatingOfTheUser()
    {
        var (unitOfWork, context, _) = await CreateDatabase();
        var (user, other) = await Setup(unitOfWork, context);

        var series = await unitOfWork.SeriesRepository.GetRecentlyUpdatedSeriesAsync(user, null);
        var seriesOfOther = await unitOfWork.SeriesRepository.GetRecentlyUpdatedSeriesAsync(other, null);

        Assert.Equal([("Rated", 4.5f), ("Unrated", 0f)], series.Select(s => (s.SeriesName, s.UserRating)).Order());
        Assert.Equal([("Rated", 2f), ("Unrated", 0f)], seriesOfOther.Select(s => (s.SeriesName, s.UserRating)).Order());
    }

    [Fact]
    public async Task ChaptersHaveTheRatingOfTheUser()
    {
        var (unitOfWork, context, _) = await CreateDatabase();
        var (user, other) = await Setup(unitOfWork, context);
        var seriesId = context.Series.Single(s => s.Name == "Rated").Id;

        async Task<List<float>> Ratings(int userId)
        {
            var volumes = await unitOfWork.VolumeRepository.GetVolumesDtoAsync(seriesId, userId);
            return volumes.SelectMany(v => v.Chapters).OrderBy(c => c.MinNumber).Select(c => c.UserRating).ToList();
        }

        Assert.Equal([4.2f, 0f], await Ratings(user));
        Assert.Equal([1f, 0f], await Ratings(other));
    }

    private static async Task<(int User, int Other)> Setup(IUnitOfWork unitOfWork, DataContext context)
    {
        var rated = CreateSeries("Rated");
        var library = new LibraryBuilder("Books", LibraryType.Book).WithSeries(rated).WithSeries(CreateSeries("Unrated")).Build();
        var user = new AppUserBuilder("user", "user@example.com").WithLibrary(library).Build();
        var other = new AppUserBuilder("other", "other@example.com").WithLibrary(library).Build();
        context.AppUser.AddRange(user, other);
        await unitOfWork.CommitAsync();

        var chapter = rated.Volumes.Single().Chapters.Single(c => c.MinNumber == 1);
        context.AppUserRating.AddRange(
            new AppUserRating { AppUserId = user.Id, SeriesId = rated.Id, Rating = 4.5f, HasBeenRated = true },
            new AppUserRating { AppUserId = other.Id, SeriesId = rated.Id, Rating = 2, HasBeenRated = true });
        context.AppUserChapterRating.AddRange(
            new AppUserChapterRating { AppUserId = user.Id, SeriesId = rated.Id, ChapterId = chapter.Id, Rating = 4.2f, HasBeenRated = true },
            new AppUserChapterRating { AppUserId = other.Id, SeriesId = rated.Id, ChapterId = chapter.Id, Rating = 1, HasBeenRated = true });
        await unitOfWork.CommitAsync();
        context.ChangeTracker.Clear();

        return (user.Id, other.Id);
    }

    private static Series CreateSeries(string name)
    {
        var volume = new VolumeBuilder("1")
            .WithChapter(new ChapterBuilder("1").WithPages(10).Build())
            .WithChapter(new ChapterBuilder("2").WithPages(10).Build())
            .Build();

        return new SeriesBuilder(name).WithVolume(volume).Build();
    }
}
