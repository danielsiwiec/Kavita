using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.Common;
using Kavita.Common.Extensions;
using Kavita.Models.DTOs.Koreader;
using Kavita.Models.DTOs.Progress;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Entities.User;
using Kavita.Services.Helpers;
using Kavita.Services.Kobo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kavita.Services;

public sealed class KoreaderHighlightService(
    IUnitOfWork unitOfWork,
    IBookService bookService,
    ILocalizationService localizationService,
    ILogger<KoreaderHighlightService> logger) : IKoreaderHighlightService
{
    /// <summary>
    /// Kept in the id Kavita has for devices, so highlights made in Kavita or on a Kobo are never taken for one of these
    /// </summary>
    public const string IdPrefix = "koreader-";
    /// <summary>
    /// KOReader counts the files of a book, and can leave out one that Kavita counts
    /// </summary>
    private const int NearbyPages = 3;
    /// <summary>
    /// A device that gave up waiting sends the same again, which must not add them twice
    /// </summary>
    private static readonly SemaphoreSlim SaveLock = new(1, 1);

    public async Task<KoreaderHighlightsResultDto> Save(KoreaderHighlightsDto dto, int userId, CancellationToken ct = default)
    {
        var file = await unitOfWork.MangaFileRepository.GetByKoreaderHash(dto.Document, ct);
        if (file is not { Format: MangaFormat.Epub } || !await unitOfWork.UserRepository.HasAccessToChapter(userId, file.ChapterId, ct))
        {
            logger.LogWarning("KOReader highlights for unknown book: {BookHash}", dto.Document.Sanitize());
            throw new KavitaException(await localizationService.TranslateAsync(userId, "file-missing"));
        }

        await SaveLock.WaitAsync(ct);
        try
        {
            return await Save(dto, file, userId, ct);
        }
        finally
        {
            SaveLock.Release();
        }
    }

    private async Task<KoreaderHighlightsResultDto> Save(KoreaderHighlightsDto dto, MangaFile file, int userId, CancellationToken ct)
    {
        var parents = await unitOfWork.ChapterRepository.GetParentIdsForChapter(file.ChapterId, ct)
                      ?? throw new KavitaException(await localizationService.TranslateAsync(userId, "chapter-doesnt-exist"));
        var annotations = await unitOfWork.DataContext.AppUserAnnotation
            .Where(a => a.AppUserId == userId && a.ChapterId == file.ChapterId && a.KoboId.StartsWith(IdPrefix))
            .ToListAsync(ct);
        var result = new KoreaderHighlightsResultDto();

        foreach (var annotation in annotations.Where(a => dto.Deleted.Any(id => a.KoboId == IdPrefix + id)).ToList())
        {
            annotations.Remove(annotation);
            unitOfWork.AnnotationRepository.Remove(annotation);
            result.Deleted++;
        }

        var documents = new Dictionary<int, HtmlDocument?>();
        foreach (var highlight in dto.Highlights.Where(h => !string.IsNullOrWhiteSpace(h.Text)))
        {
            var (page, location, isInText) = await Locate(file, highlight, documents);
            var annotation = annotations.Find(a => a.KoboId == IdPrefix + highlight.Id);
            var isNew = annotation == null;
            if (annotation == null)
            {
                var created = GetCreated(highlight);
                annotation = new AppUserAnnotation
                {
                    KoboId = IdPrefix + highlight.Id,
                    XPath = location.StartXPath,
                    ChapterId = file.ChapterId,
                    VolumeId = parents.VolumeId,
                    SeriesId = parents.SeriesId,
                    LibraryId = parents.LibraryId,
                    AppUserId = userId,
                    Created = created.LocalDateTime,
                    CreatedUtc = created.UtcDateTime
                };
                annotations.Add(annotation);
                unitOfWork.AnnotationRepository.Attach(annotation);
            }

            annotation.XPath = location.StartXPath;
            annotation.EndingXPath = location.EndXPath;
            annotation.SelectedText = location.Text;
            annotation.HighlightCount = location.Text.Length;
            annotation.PageNumber = page;
            annotation.ChapterTitle = highlight.Chapter?.Trim();
            annotation.SelectedSlotIndex = GetSlotIndex(highlight.Color);
            if (isNew || highlight.NoteChanged)
            {
                annotation.Comment = KoboSyncService.BuildComment(highlight.Note);
                annotation.CommentHtml = KoboSyncService.BuildCommentHtml(highlight.Note);
                annotation.CommentPlainText = string.IsNullOrWhiteSpace(highlight.Note) ? null : highlight.Note;
            }

            result.Saved++;
            if (!isInText) result.NotInText++;
        }

        await unitOfWork.CommitAsync(ct);
        logger.LogInformation("KOReader highlights in {File}: {Saved} saved, {NotInText} of them not found in the text, {Deleted} deleted",
            file.FilePath, result.Saved, result.NotInText, result.Deleted);

        return result;
    }

    /// <summary>
    /// A highlight that isn't found in the text is kept as well, but then only shows in lists
    /// </summary>
    private async Task<(int Page, HighlightLocation Location, bool IsInText)> Locate(MangaFile file, KoreaderHighlightDto highlight,
        Dictionary<int, HtmlDocument?> documents)
    {
        var position = new ProgressDto { VolumeId = 0, ChapterId = 0, SeriesId = 0, LibraryId = 0, PageNum = 0 };
        KoreaderHelper.UpdateProgressDto(position, highlight.Start);

        var pages = Enumerable.Range(position.PageNum - NearbyPages, 2 * NearbyPages + 1)
            .Where(p => p >= 0 && p < file.Pages)
            .OrderBy(p => Math.Abs(p - position.PageNum));
        foreach (var page in pages)
        {
            if (!documents.TryGetValue(page, out var document))
            {
                (document, _) = await bookService.GetDocumentAsync(file.FilePath, string.Empty, page);
                documents[page] = document;
            }

            var xPath = page == position.PageNum ? position.BookScrollId : null;
            var location = document == null ? null : KoreaderHighlightHelper.Find(document, xPath, highlight.Text);
            if (location != null) return (page, location, true);
        }

        var element = position.BookScrollId ?? KoreaderHighlightHelper.Body;
        return (Math.Clamp(position.PageNum, 0, Math.Max(file.Pages - 1, 0)), new HighlightLocation(element, element, highlight.Text), false);
    }

    /// <summary>
    /// The clock of a device can be wrong, but nothing was made in the future
    /// </summary>
    private static DateTimeOffset GetCreated(KoreaderHighlightDto highlight)
    {
        var now = DateTimeOffset.UtcNow;
        return highlight.Created is > 0 && highlight.Created < now.ToUnixTimeSeconds()
            ? DateTimeOffset.FromUnixTimeSeconds((long) highlight.Created.Value)
            : now;
    }

    /// <summary>
    /// The closest of Kavita's default colors: cyan, green, yellow, orange, magenta
    /// </summary>
    private static int GetSlotIndex(string? color)
    {
        return color?.ToLowerInvariant() switch
        {
            "cyan" or "blue" => 0,
            "green" or "olive" => 1,
            "orange" or "red" => 3,
            "purple" => 4,
            _ => 2 // Yellow. Also for gray, which is what KOReader uses on black and white screens
        };
    }
}
