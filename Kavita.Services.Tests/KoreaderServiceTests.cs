using Kavita.API.Services;
using Kavita.API.Services.Reading;
using Kavita.Database;
using Kavita.Database.Tests;
using Kavita.Models.Builders;
using Kavita.Models.DTOs.Koreader;
using Kavita.Models.DTOs.Progress;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Entities.Progress;
using Kavita.Services.Builders;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests;

public class KoreaderServiceTests(ITestOutputHelper outputHelper) : AbstractDbTest(outputHelper)
{
    private const string Hash = "0123456789ABCDEF0123456789ABCDEF";
    private const int Pages = 20;
    private readonly IReaderService _readerService = Substitute.For<IReaderService>();
    private readonly IBookProgressService _bookProgressService = Substitute.For<IBookProgressService>();

    [Theory]
    [InlineData(MangaFormat.Epub, "/body/DocFragment[20]/body/p[1]/text().0")]
    [InlineData(MangaFormat.Pdf, "20")]
    public async Task SaveProgress_ReadsTheWholeBook_WhenKoreaderIsAtTheEnd(MangaFormat format, string position)
    {
        var (service, _, userId) = await Setup(format);

        var saved = await Save(service, userId, position, 1);

        Assert.Equal(Pages, saved.PageNum);
        Assert.Null(saved.BookScrollId);
    }

    [Theory]
    [InlineData(MangaFormat.Epub, "/body/DocFragment[20]/body/p[1]/text().0", "//body/p[1]")]
    [InlineData(MangaFormat.Pdf, "20", null)]
    public async Task SaveProgress_KeepsThePosition_WhenKoreaderIsNotAtTheEnd(MangaFormat format, string position, string? scrollId)
    {
        var (service, _, userId) = await Setup(format);

        var saved = await Save(service, userId, position, 0.9999f);

        Assert.Equal(Pages - 1, saved.PageNum);
        Assert.Equal(scrollId, saved.BookScrollId);
    }

    [Fact]
    public async Task SaveProgress_KeepsThePosition_WhenTheFileHasNoPages()
    {
        var (service, _, userId) = await Setup(MangaFormat.Epub, 0);

        var saved = await Save(service, userId, "/body/DocFragment[20]/body/p[1]/text().0", 1);

        Assert.Equal(Pages - 1, saved.PageNum);
    }

    [Theory]
    [InlineData(MangaFormat.Epub, Pages, "/body/DocFragment[20].0", 1)]
    [InlineData(MangaFormat.Pdf, Pages, "20", 1)]
    [InlineData(MangaFormat.Epub, 10, "/body/DocFragment[11].0", 0.5)]
    [InlineData(MangaFormat.Pdf, 10, "11", 0.5)]
    public async Task GetProgress_NeverGoesPastTheLastPage(MangaFormat format, int pagesRead, string expectedPosition, float expectedPercentage)
    {
        var (service, context, userId) = await Setup(format);
        var chapter = context.Chapter.Single();
        var volume = context.Volume.Single();
        context.AppUserProgresses.Add(new AppUserProgress
        {
            AppUserId = userId, ChapterId = chapter.Id, VolumeId = volume.Id, SeriesId = volume.SeriesId, LibraryId = context.Series.Single().LibraryId,
            PagesRead = pagesRead
        });
        await context.SaveChangesAsync();

        var progress = await service.GetProgress(Hash.ToLowerInvariant(), userId);

        Assert.Equal(expectedPosition, progress.progress);
        Assert.Equal(expectedPercentage, progress.percentage);
    }

    [Fact]
    public async Task GetProgress_SendsHowFarTheUserReallyIs()
    {
        var (service, context, userId) = await Setup(MangaFormat.Epub);
        var chapter = context.Chapter.Single();
        var volume = context.Volume.Single();
        context.AppUserProgresses.Add(new AppUserProgress
        {
            AppUserId = userId, ChapterId = chapter.Id, VolumeId = volume.Id, SeriesId = volume.SeriesId, LibraryId = context.Series.Single().LibraryId,
            PagesRead = 10
        });
        await context.SaveChangesAsync();
        _bookProgressService.GetPercentage(Arg.Is<ProgressDto>(p => p.PageNum == 10), userId, Arg.Any<MangaFile>(), Arg.Any<CancellationToken>())
            .Returns(0.0512f);

        var progress = await service.GetProgress(Hash.ToLowerInvariant(), userId);

        Assert.Equal(0.0512f, progress.percentage);
    }

    private async Task<ProgressDto> Save(KoreaderService service, int userId, string position, float percentage)
    {
        ProgressDto? saved = null;
        await _readerService.SaveReadingProgress(Arg.Do<ProgressDto>(p => saved = p), userId, Arg.Any<bool>(), Arg.Any<CancellationToken>());

        await service.SaveProgress(new KoreaderBookDto { document = Hash.ToLowerInvariant(), progress = position, percentage = percentage }, userId);

        Assert.NotNull(saved);
        return saved;
    }

    private async Task<(KoreaderService Service, DataContext Context, int UserId)> Setup(MangaFormat format, int filePages = Pages)
    {
        var (unitOfWork, context, _) = await CreateDatabase();
        var file = new MangaFileBuilder("book", format, filePages).Build();
        file.KoreaderHash = Hash;
        var chapter = new ChapterBuilder("1").WithPages(Pages).WithFile(file).Build();
        var series = new SeriesBuilder("Book").WithVolume(new VolumeBuilder("1").WithChapter(chapter).Build()).Build();
        var library = new LibraryBuilder("Books", LibraryType.Book).WithSeries(series).Build();
        var user = new AppUserBuilder("user", "user@example.com").WithLibrary(library).Build();
        context.AppUser.Add(user);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        return (new KoreaderService(_readerService, _bookProgressService, unitOfWork, Substitute.For<ILocalizationService>(), Substitute.For<ILogger<KoreaderService>>()), context, user.Id);
    }
}
