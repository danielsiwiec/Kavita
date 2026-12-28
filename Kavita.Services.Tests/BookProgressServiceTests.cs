using System.IO.Abstractions.TestingHelpers;
using System.IO.Compression;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.Database;
using Kavita.Database.Tests;
using Kavita.Models.Builders;
using Kavita.Models.DTOs.Progress;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Entities.Progress;
using Kavita.Services.Builders;
using Kavita.Services.Reading;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests;

/// <summary>
/// The EPUB has 5 sections with 1000 letters: a cover without any, 100, 100, and 8 paragraphs of 100, and pictures without any
/// </summary>
public class BookProgressServiceTests(ITestOutputHelper outputHelper) : AbstractDbTest(outputHelper)
{
    private const int Pages = 5;
    private readonly string _epub = CreateEpub(0, 1, 1, 8, 0);
    private readonly MockFileSystem _configFiles = new();

    [Theory]
    [InlineData(1, null, 0)]
    [InlineData(2, null, 0.1)]
    [InlineData(3, null, 0.2)]
    [InlineData(3, "//body/div/p[1]", 0.2)]
    [InlineData(3, "//body/div/p[4]", 0.5)]
    [InlineData(3, "//body/div/p[8]", 0.9)]
    [InlineData(3, "//body/div/p[99]", 0.2)]
    public async Task CountsTheTextBeforeThePosition(int pagesRead, string? scrollId, float expected)
    {
        var (service, context, userId) = await Setup(MangaFormat.Epub, _epub);
        await ReadTo(context, userId, pagesRead, scrollId);

        var book = Assert.Single(await service.GetInProgress(userId));

        Assert.Equal(expected, book.Percentage, 0.001f);
        Assert.Equal(pagesRead, book.PagesRead);
        Assert.Equal(Pages, book.Pages);
        Assert.Equal(context.Chapter.Single().Id, book.ChapterId);
        Assert.Equal(context.Volume.Single().Id, book.VolumeId);
        Assert.Equal(context.Series.Single().Id, book.SeriesId);
    }

    [Fact]
    public async Task IsNeverAtTheEnd_WhileTheBookIsInProgress()
    {
        var (service, context, userId) = await Setup(MangaFormat.Epub, _epub);
        await ReadTo(context, userId, 4, null);

        Assert.Equal(0.99f, Assert.Single(await service.GetInProgress(userId)).Percentage);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(Pages)]
    public async Task LeavesOutBooksThatAreNotInProgress(int pagesRead)
    {
        var (service, context, userId) = await Setup(MangaFormat.Epub, _epub);
        await ReadTo(context, userId, pagesRead, null);

        Assert.Empty(await service.GetInProgress(userId));
    }

    [Fact]
    public async Task LeavesOutWhatOthersRead()
    {
        var (service, context, userId) = await Setup(MangaFormat.Epub, _epub);
        await ReadTo(context, userId, 2, null);

        Assert.Empty(await service.GetInProgress(userId + 1));
    }

    [Fact]
    public async Task LeavesPagesOfOtherFormatsAlone()
    {
        var (service, context, userId) = await Setup(MangaFormat.Pdf, "/books/book.pdf");
        await ReadTo(context, userId, 2, null);

        Assert.Empty(await service.GetInProgress(userId));
    }

    [Fact]
    public async Task LeavesOutBooksThatCannotBeRead()
    {
        var (service, context, userId) = await Setup(MangaFormat.Epub, "/books/missing.epub");
        await ReadTo(context, userId, 2, null);

        Assert.Empty(await service.GetInProgress(userId));
    }

    [Theory]
    [InlineData(MangaFormat.Epub)]
    [InlineData(MangaFormat.Pdf)]
    public async Task PrefersWhatTheDeviceSent(MangaFormat format)
    {
        var (service, context, userId) = await Setup(format, _epub);
        await ReadTo(context, userId, 2, "//body/div/p[1]");

        await service.SavePercentage(Progress(context, 2, "//body/div/p[1]"), userId, 0.0512f);

        Assert.Equal(0.0512f, Assert.Single(await service.GetInProgress(userId)).Percentage);
        Assert.Equal(0.0512f, await service.GetPercentage(Progress(context, 2, "//body/div/p[1]"), userId, context.MangaFile.Single()));
    }

    [Theory]
    [InlineData(3, "//body/div/p[1]", 0.2)]
    [InlineData(2, "//body/div/p[2]", 0.1)]
    [InlineData(2, null, 0.1)]
    public async Task ForgetsWhatTheDeviceSent_WhenTheUserReadsOn(int pagesRead, string? scrollId, float expected)
    {
        var (service, context, userId) = await Setup(MangaFormat.Epub, _epub);
        await service.SavePercentage(Progress(context, 2, "//body/div/p[1]"), userId, 0.7f);

        await ReadTo(context, userId, pagesRead, scrollId);

        Assert.Equal(expected, Assert.Single(await service.GetInProgress(userId)).Percentage, 0.001f);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(-1)]
    [InlineData(float.NaN)]
    public async Task IgnoresPercentagesThatAreNotInProgress(float percentage)
    {
        var (service, context, userId) = await Setup(MangaFormat.Epub, _epub);
        await ReadTo(context, userId, 2, null);

        await service.SavePercentage(Progress(context, 2, null), userId, percentage);

        Assert.Equal(0.1f, Assert.Single(await service.GetInProgress(userId)).Percentage, 0.001f);
    }

    [Fact]
    public async Task StartsOver_WhenTheFileIsBroken()
    {
        var (service, context, userId) = await Setup(MangaFormat.Epub, _epub);
        await ReadTo(context, userId, 2, null);
        await service.SavePercentage(Progress(context, 2, null), userId, 0.3f);
        var file = Assert.Single(_configFiles.AllFiles, f => f.EndsWith(BookProgressService.FileName));
        await _configFiles.File.WriteAllTextAsync(file, "{\"1-");

        Assert.Equal(0.1f, Assert.Single(await service.GetInProgress(userId)).Percentage, 0.001f);

        await service.SavePercentage(Progress(context, 2, null), userId, 0.4f);
        Assert.Equal(0.4f, Assert.Single(await service.GetInProgress(userId)).Percentage);
    }

    private static ProgressDto Progress(DataContext context, int pagesRead, string? scrollId)
    {
        var volume = context.Volume.Single();
        return new ProgressDto
        {
            ChapterId = context.Chapter.Single().Id, VolumeId = volume.Id, SeriesId = volume.SeriesId, LibraryId = context.Series.Single().LibraryId,
            PageNum = pagesRead, BookScrollId = scrollId
        };
    }

    private static async Task ReadTo(DataContext context, int userId, int pagesRead, string? scrollId)
    {
        var progress = Progress(context, pagesRead, scrollId);
        context.AppUserProgresses.Add(new AppUserProgress
        {
            AppUserId = userId, ChapterId = progress.ChapterId, VolumeId = progress.VolumeId, SeriesId = progress.SeriesId,
            LibraryId = progress.LibraryId, PagesRead = pagesRead, BookScrollId = scrollId
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
    }

    private async Task<(BookProgressService Service, DataContext Context, int UserId)> Setup(MangaFormat format, string path)
    {
        var (unitOfWork, context, _) = await CreateDatabase();
        var chapter = new ChapterBuilder("1").WithPages(Pages).WithFile(new MangaFileBuilder(path, format, Pages).Build()).Build();
        var series = new SeriesBuilder("Book").WithVolume(new VolumeBuilder("1").WithChapter(chapter).Build()).Build();
        var user = new AppUserBuilder("user", "user@example.com")
            .WithLibrary(new LibraryBuilder("Books", LibraryType.Book).WithSeries(series).Build()).Build();
        context.AppUser.Add(user);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var directoryService = new DirectoryService(Substitute.For<ILogger<DirectoryService>>(), _configFiles);
        _configFiles.AddDirectory(directoryService.ConfigDirectory);
        var bookService = new BookService(Substitute.For<ILogger<BookService>>(), directoryService, Substitute.For<IMediaErrorService>(),
            Substitute.For<IUnitOfWork>());
        // As in the server, where entries without a size throw
        var cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = 1024 * 1024 });

        return (new BookProgressService(unitOfWork, bookService, directoryService, cache, Substitute.For<ILogger<BookProgressService>>()),
            context, user.Id);
    }

    private static string CreateEpub(params int[] paragraphsPerSection)
    {
        var path = Path.Join(Directory.CreateTempSubdirectory("book-progress").FullName, "book.epub");
        using var epub = ZipFile.Open(path, ZipArchiveMode.Create);
        var sections = paragraphsPerSection.Select((paragraphs, i) => (Id: $"s{i}", Paragraphs: paragraphs)).ToList();

        Add("mimetype", "application/epub+zip");
        Add("META-INF/container.xml", """
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles><rootfile full-path="content.opf" media-type="application/oebps-package+xml"/></rootfiles>
            </container>
            """);
        Add("content.opf", $"""
            <package version="3.0" unique-identifier="id" xmlns="http://www.idpf.org/2007/opf">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:identifier id="id">book</dc:identifier><dc:title>Book</dc:title><dc:language>en</dc:language>
              </metadata>
              <manifest>
                <item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
                {string.Concat(sections.Select(s => $"<item id=\"{s.Id}\" href=\"{s.Id}.xhtml\" media-type=\"application/xhtml+xml\"/>"))}
              </manifest>
              <spine>{string.Concat(sections.Select(s => $"<itemref idref=\"{s.Id}\"/>"))}</spine>
            </package>
            """);
        Add("nav.xhtml", """
            <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
              <head><title>Contents</title></head><body><nav epub:type="toc"><ol><li><a href="s1.xhtml">One</a></li></ol></nav></body>
            </html>
            """);
        foreach (var section in sections)
        {
            var text = string.Concat(Enumerable.Repeat($"<p>{new string('a', 100)}</p>", section.Paragraphs));
            Add($"{section.Id}.xhtml", $"<html xmlns=\"http://www.w3.org/1999/xhtml\"><head></head><body><div>{text}</div></body></html>");
        }

        return path;

        void Add(string name, string content)
        {
            using var writer = new StreamWriter(epub.CreateEntry(name).Open());
            writer.Write(content);
        }
    }
}
