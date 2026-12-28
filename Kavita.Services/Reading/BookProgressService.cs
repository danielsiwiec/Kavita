using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Database;
using Kavita.API.Services;
using Kavita.API.Services.Reading;
using Kavita.Models.DTOs.Progress;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Services.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Reading;

public sealed class BookProgressService(
    IUnitOfWork unitOfWork,
    IBookService bookService,
    IDirectoryService directoryService,
    IMemoryCache cache,
    ILogger<BookProgressService> logger) : IBookProgressService
{
    /// <summary>
    /// JSON in the config directory. A column would need a migration, which would conflict with upstream's on every rebase
    /// </summary>
    public const string FileName = "book-progress.json";
    /// <summary>
    /// Text after the position can be missing, as in a book that ends with pictures. Only a finished book is at 100%
    /// </summary>
    private const float MaxPercentage = 0.99f;
    private static readonly SemaphoreSlim FileLock = new(1, 1);

    private readonly string _path = Path.Join(directoryService.ConfigDirectory, FileName);

    public async Task<IList<BookProgressDto>> GetInProgress(int userId, CancellationToken ct = default)
    {
        var chapters = await unitOfWork.DataContext.AppUserProgresses
            .AsNoTracking()
            .Where(p => p.AppUserId == userId && p.PagesRead > 0 && p.PagesRead < p.Chapter.Pages)
            .Select(p => new
            {
                p.Chapter.Volume.SeriesId,
                p.Chapter.VolumeId,
                p.ChapterId,
                p.PagesRead,
                p.Chapter.Pages,
                p.BookScrollId,
                File = p.Chapter.Files.OrderBy(f => f.Id).FirstOrDefault()
            })
            .ToListAsync(ct);
        var sent = await Load(ct);

        var result = new List<BookProgressDto>();
        foreach (var chapter in chapters.Where(c => c.File != null))
        {
            var percentage = GetSent(sent, userId, chapter.ChapterId, chapter.PagesRead, chapter.BookScrollId)
                             ?? await Calculate(chapter.File!, chapter.PagesRead, chapter.BookScrollId, ct);
            if (percentage == null) continue;

            result.Add(new BookProgressDto
            {
                SeriesId = chapter.SeriesId,
                VolumeId = chapter.VolumeId,
                ChapterId = chapter.ChapterId,
                PagesRead = chapter.PagesRead,
                Pages = chapter.Pages,
                Percentage = percentage.Value
            });
        }

        return result;
    }

    public async Task<float?> GetPercentage(ProgressDto progress, int userId, MangaFile file, CancellationToken ct = default)
    {
        if (progress.PageNum <= 0) return null;

        return GetSent(await Load(ct), userId, progress.ChapterId, progress.PageNum, progress.BookScrollId)
               ?? await Calculate(file, progress.PageNum, progress.BookScrollId, ct);
    }

    public async Task SavePercentage(ProgressDto progress, int userId, float percentage, CancellationToken ct = default)
    {
        if (percentage is not (> 0 and < 1)) return;

        await FileLock.WaitAsync(ct);
        try
        {
            var sent = await Load(ct);
            sent[Key(userId, progress.ChapterId)] = new SentPercentage(progress.PageNum, progress.BookScrollId, percentage);

            var tempFile = _path + ".tmp";
            await directoryService.FileSystem.File.WriteAllTextAsync(tempFile, JsonSerializer.Serialize(sent), ct);
            directoryService.FileSystem.File.Move(tempFile, _path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The position itself matters more, and the text gives a good percentage as well
            logger.LogWarning(ex, "Could not keep the percentage in {File}", _path);
        }
        finally
        {
            FileLock.Release();
        }
    }

    private async Task<Dictionary<string, SentPercentage>> Load(CancellationToken ct)
    {
        try
        {
            if (!directoryService.FileSystem.File.Exists(_path)) return [];

            return JsonSerializer.Deserialize<Dictionary<string, SentPercentage>>(
                await directoryService.FileSystem.File.ReadAllTextAsync(_path, ct)) ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "{File} is unreadable, percentages come from the text until devices send them again", _path);
            return [];
        }
    }

    /// <summary>
    /// Reading on in Kavita, or marking a book as (un)read, changes the position, and with it ends what the device sent
    /// </summary>
    private static float? GetSent(Dictionary<string, SentPercentage> sent, int userId, int chapterId, int pagesRead, string? scrollId)
    {
        return sent.TryGetValue(Key(userId, chapterId), out var last) && last.PagesRead == pagesRead && last.BookScrollId == scrollId
            ? last.Percentage
            : null;
    }

    private static string Key(int userId, int chapterId) => $"{userId}-{chapterId}";

    /// <summary>
    /// The share of the text before the position. Null for anything but EPUBs, where a page is a page
    /// </summary>
    private async Task<float?> Calculate(MangaFile file, int pagesRead, string? scrollId, CancellationToken ct)
    {
        if (file.Format != MangaFormat.Epub) return null;

        var fileKey = $"book-progress-{file.Id}-{file.LastModifiedUtc.Ticks}";
        var letters = await Cached(fileKey, () => bookService.GetWordCountsPerPage(file.FilePath, ct));
        var total = letters?.Values.Sum(l => (long) l) ?? 0;
        if (total == 0) return null;

        var before = letters!.Where(l => l.Key < pagesRead).Sum(l => (long) l.Value);
        if (!string.IsNullOrEmpty(scrollId) && letters!.TryGetValue(pagesRead, out var lettersOnPage))
        {
            var words = await Cached($"{fileKey}-{pagesRead}-{scrollId}",
                () => bookService.GetWordCountBetweenXPaths(file.FilePath, string.Empty, pagesRead, scrollId, pagesRead, ct));
            before += Math.Min((long) words * WordCountAnalyzerService.AverageCharactersPerWord, lettersOnPage);
        }

        return Math.Min(before / (float) total, MaxPercentage);
    }

    private async Task<T?> Cached<T>(string key, Func<Task<T>> create)
    {
        if (cache.TryGetValue(key, out T? cached)) return cached;

        var value = await create();
        // The cache of the server has a size limit in bytes, so every entry needs one
        cache.Set(key, value, new MemoryCacheEntryOptions { Size = 1024, SlidingExpiration = TimeSpan.FromDays(1) });
        return value;
    }

    private sealed record SentPercentage(int PagesRead, string? BookScrollId, float Percentage);
}
