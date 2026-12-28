using HtmlAgilityPack;
using Kavita.API.Services;
using Kavita.Common;
using Kavita.Database;
using Kavita.Database.Tests;
using Kavita.Models.Builders;
using Kavita.Models.DTOs.Koreader;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Entities.User;
using Kavita.Services.Builders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests;

/// <summary>
/// The book has 10 pages, each with "First on page N." and "Second on page N."
/// </summary>
public class KoreaderHighlightServiceTests(ITestOutputHelper outputHelper) : AbstractDbTest(outputHelper)
{
    private const string Hash = "0123456789ABCDEF0123456789ABCDEF";
    private const int Pages = 10;
    private const string Id = "2026-12-28 20:15:42";
    private readonly IBookService _bookService = Substitute.For<IBookService>();

    [Fact]
    public async Task SavesAHighlight()
    {
        var (service, context, userId) = await Setup();
        var created = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        var result = await Save(service, userId, Highlight() with
        {
            Note = "A <note>", Color = "green", Chapter = " Chapter 4 ", Created = created.ToUnixTimeSeconds()
        });

        Assert.Equal(new KoreaderHighlightsResultDto { Saved = 1 }, result);
        var saved = Assert.Single(await GetAnnotations(context));
        var chapter = context.Chapter.Single();
        Assert.Equal((userId, chapter.Id, chapter.VolumeId), (saved.AppUserId, saved.ChapterId, saved.VolumeId));
        Assert.Equal((context.Series.Single().Id, context.Series.Single().LibraryId), (saved.SeriesId, saved.LibraryId));
        Assert.Equal(4, saved.PageNumber);
        Assert.Equal(("//body/div[1]/p[2]", "//body/div[1]/p[2]"), (saved.XPath, saved.EndingXPath));
        Assert.Equal(("Second on page 4", 16), (saved.SelectedText, saved.HighlightCount));
        Assert.Equal("Chapter 4", saved.ChapterTitle);
        Assert.Equal(1, saved.SelectedSlotIndex);
        Assert.Equal("A <note>", saved.CommentPlainText);
        Assert.Equal("<p>A &lt;note&gt;</p>", saved.CommentHtml);
        Assert.Contains("\"insert\"", saved.Comment);
        Assert.Equal(created.UtcDateTime, saved.CreatedUtc);
    }

    [Fact]
    public async Task DoesNotAddTheSameHighlightTwice()
    {
        var (service, context, userId) = await Setup();

        await Save(service, userId, Highlight());
        await Save(service, userId, Highlight());

        Assert.Single(await GetAnnotations(context));
    }

    [Fact]
    public async Task ChangesAHighlight()
    {
        var (service, context, userId) = await Setup();
        await Save(service, userId, Highlight());
        var before = Assert.Single(await GetAnnotations(context));

        await Save(service, userId, Highlight() with { Text = "First on page 4.\nSecond", Start = Position(4, 1), Color = "red" });

        var after = Assert.Single(await GetAnnotations(context));
        Assert.Equal((before.Id, before.CreatedUtc), (after.Id, after.CreatedUtc));
        Assert.Equal(("//body/div[1]/p[1]", "//body/div[1]/p[2]"), (after.XPath, after.EndingXPath));
        Assert.Equal("First on page 4.\nSecond", after.SelectedText);
        Assert.Equal(3, after.SelectedSlotIndex);
    }

    [Theory]
    [InlineData(false, null, "Written in Kavita")]
    [InlineData(true, null, null)]
    [InlineData(true, "New", "New")]
    public async Task ReplacesAComment_OnlyIfTheNoteChanged(bool changed, string? note, string? expected)
    {
        var (service, context, userId) = await Setup();
        await Save(service, userId, Highlight());
        var saved = context.AppUserAnnotation.Single();
        saved.CommentPlainText = saved.Comment = saved.CommentHtml = "Written in Kavita";
        await context.SaveChangesAsync();

        await Save(service, userId, Highlight() with { Color = "red", Note = note, NoteChanged = changed });

        saved = Assert.Single(await GetAnnotations(context));
        Assert.Equal(expected, saved.CommentPlainText);
        Assert.Equal(expected == null, saved.Comment == null);
        Assert.Equal(expected == null, saved.CommentHtml == null);
    }

    [Fact]
    public async Task DeletesOnlyWhatItIsToldTo()
    {
        var (service, context, userId) = await Setup();
        await Save(service, userId, Highlight(), Highlight() with { Id = "other" });
        var chapter = context.Chapter.Single();
        // Made in Kavita, or on a Kobo
        context.AppUserAnnotation.Add(new AppUserAnnotation
        {
            KoboId = Id, XPath = "//body", SelectedText = "Mine", AppUserId = userId, ChapterId = chapter.Id, VolumeId = chapter.VolumeId,
            SeriesId = context.Series.Single().Id, LibraryId = context.Series.Single().LibraryId
        });
        await context.SaveChangesAsync();

        var result = await service.Save(new KoreaderHighlightsDto { Document = Hash, Deleted = [Id, "unknown"] }, userId);

        Assert.Equal(new KoreaderHighlightsResultDto { Deleted = 1 }, result);
        Assert.Equal([Id, KoreaderHighlightService.IdPrefix + "other"], (await GetAnnotations(context)).Select(a => a.KoboId).Order());
    }

    [Theory]
    [InlineData(4, 5)]
    [InlineData(4, 1)]
    [InlineData(0, 1)]
    [InlineData(9, 8)]
    [InlineData(12, 9)]
    public async Task LooksOnThePagesNearby(int sentPage, int page)
    {
        var (service, context, userId) = await Setup();

        var result = await Save(service, userId, Highlight() with { Start = Position(sentPage, 1), Text = $"First on page {page}." });

        Assert.Equal(0, result.NotInText);
        var saved = Assert.Single(await GetAnnotations(context));
        Assert.Equal((page, "//body/div[1]/p[1]"), (saved.PageNumber, saved.XPath));
    }

    [Theory]
    [InlineData("/body/DocFragment[5]/body/div/p[2]/text().7", 4, "//body/div/p[2]")]
    [InlineData("/body/DocFragment[99]/body/div/p[2]/text().7", 9, "//body/div/p[2]")]
    [InlineData("/body/DocFragment[5].0", 4, "//body")]
    [InlineData("nonsense", 0, "//body")]
    [InlineData("", 0, "//body")]
    public async Task KeepsAHighlight_WhenItsTextIsNotInTheBook(string start, int page, string xPath)
    {
        var (service, context, userId) = await Setup();

        var result = await Save(service, userId, Highlight() with { Start = start, Text = "Edited by hand" });

        Assert.Equal(new KoreaderHighlightsResultDto { Saved = 1, NotInText = 1 }, result);
        var saved = Assert.Single(await GetAnnotations(context));
        Assert.Equal((page, xPath, "Edited by hand"), (saved.PageNumber, saved.XPath, saved.SelectedText));
    }

    [Fact]
    public async Task ReadsEachPageOnce()
    {
        var (service, _, userId) = await Setup();

        await Save(service, userId, Highlight(), Highlight() with { Id = "2", Text = "on page" }, Highlight() with { Id = "3", Text = "First" });

        await _bookService.Received(1).GetDocumentAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int?>());
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(0)]
    [InlineData(99999999999999)]
    public async Task UsesNow_WhenTheClockOfTheDeviceIsWrong(double created)
    {
        var (service, context, userId) = await Setup();

        await Save(service, userId, Highlight() with { Created = created });

        Assert.Equal(DateTime.UtcNow, Assert.Single(await GetAnnotations(context)).CreatedUtc, TimeSpan.FromMinutes(1));
    }

    [Theory]
    [InlineData(MangaFormat.Epub, "ffffffffffffffffffffffffffffffff", true)]
    [InlineData(MangaFormat.Pdf, Hash, true)]
    [InlineData(MangaFormat.Epub, Hash, false)]
    public async Task RefusesOtherBooks(MangaFormat format, string hash, bool hasAccess)
    {
        var (service, context, userId) = await Setup(format, hasAccess);

        await Assert.ThrowsAsync<KavitaException>(() =>
            service.Save(new KoreaderHighlightsDto { Document = hash, Highlights = [Highlight()] }, userId));

        Assert.Empty(await GetAnnotations(context));
    }

    private static string Position(int page, int paragraph) => $"/body/DocFragment[{page + 1}]/body/div/p[{paragraph}]/text().0";

    private static KoreaderHighlightDto Highlight() => new() { Id = Id, Start = Position(4, 2), Text = "Second on page 4" };

    private static Task<KoreaderHighlightsResultDto> Save(KoreaderHighlightService service, int userId, params KoreaderHighlightDto[] highlights)
    {
        return service.Save(new KoreaderHighlightsDto { Document = Hash.ToLowerInvariant(), Highlights = highlights }, userId);
    }

    private static Task<List<AppUserAnnotation>> GetAnnotations(DataContext context) => context.AppUserAnnotation.AsNoTracking().ToListAsync();

    private async Task<(KoreaderHighlightService Service, DataContext Context, int UserId)> Setup(MangaFormat format = MangaFormat.Epub, bool hasAccess = true)
    {
        var (unitOfWork, context, _) = await CreateDatabase();
        var file = new MangaFileBuilder("book", format, Pages).Build();
        file.KoreaderHash = Hash;
        var chapter = new ChapterBuilder("1").WithPages(Pages).WithFile(file).Build();
        var series = new SeriesBuilder("Book").WithVolume(new VolumeBuilder("1").WithChapter(chapter).Build()).Build();
        var library = new LibraryBuilder("Books", LibraryType.Book).WithSeries(series).Build();
        var user = new AppUserBuilder("user", "user@example.com").Build();
        if (hasAccess) user.Libraries.Add(library);
        else context.Library.Add(library);
        context.AppUser.Add(user);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        _bookService.GetDocumentAsync("book", string.Empty, Arg.Any<int?>()).Returns(call =>
        {
            var doc = new HtmlDocument();
            doc.LoadHtml($"<html><body><div><p>First on page {call.ArgAt<int?>(2)}.</p><p>Second on page {call.ArgAt<int?>(2)}.</p></div></body></html>");
            return (doc, call.ArgAt<int?>(2) ?? 0);
        });

        return (new KoreaderHighlightService(unitOfWork, _bookService, Substitute.For<ILocalizationService>(),
            Substitute.For<ILogger<KoreaderHighlightService>>()), context, user.Id);
    }
}
