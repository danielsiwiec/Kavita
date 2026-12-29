using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Repositories;
using Kavita.Common.Extensions;
using Kavita.Database.Extensions;
using Kavita.Models.Builders;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Models.Entities;
using Kavita.Models.Entities.Enums;
using Kavita.Models.Entities.User;
using Microsoft.EntityFrameworkCore;

namespace Kavita.Database.Repositories;
#nullable enable

public class LibraryBookRepository(DataContext context) : ILibraryBookRepository
{
    public async Task<IList<LibraryBookDto>> GetBooksForUserAsync(int userId, CancellationToken ct = default)
    {
        var libraryIds = await context.Library
            .GetUserLibraries(userId)
            .ToListAsync(ct);

        return await context.Chapter
            .Where(c => libraryIds.Contains(c.Volume.Series.LibraryId))
            .Where(c => c.Volume.Series.Library.Type == LibraryType.Book || c.Volume.Series.Library.Type == LibraryType.LightNovel)
            .OrderBy(c => c.Volume.SeriesId)
            .ThenBy(c => c.Volume.MinNumber)
            .ThenBy(c => c.SortOrder)
            .ThenBy(c => c.Id)
            .Select(c => new LibraryBookDto
            {
                SeriesId = c.Volume.SeriesId,
                ChapterId = c.Id,
                SeriesName = c.Volume.Series.Name,
                Title = c.TitleName,
                WebLinks = c.WebLinks,
                Isbn = c.ISBN,
                Authors = c.People
                    .Where(p => p.Role == PersonRole.Writer)
                    .Select(p => p.Person.Name)
                    .ToList(),
                IsFinished = c.Pages > 0 && c.UserProgress.Any(p => p.AppUserId == userId && p.PagesRead >= c.Pages)
            })
            .AsSplitQuery()
            .ToListAsync(ct);
    }

    public async Task<IList<ReadBookDto>> GetReadBooksAsync(int userId, CancellationToken ct = default)
    {
        var libraryIds = await context.Library
            .GetUserLibraries(userId)
            .ToListAsync(ct);

        var books = await context.AppUserProgresses
            .Where(p => p.AppUserId == userId && p.PagesRead > 0 && p.Chapter.Pages > 0)
            .Where(p => libraryIds.Contains(p.Chapter.Volume.Series.LibraryId))
            .Where(p => p.Chapter.Volume.Series.Library.Type == LibraryType.Book || p.Chapter.Volume.Series.Library.Type == LibraryType.LightNovel)
            .Select(p => new ReadBookDto
            {
                ChapterId = p.ChapterId,
                PagesRead = p.PagesRead,
                Pages = p.Chapter.Pages,
                Started = p.Created,
                // Marking a book as read generates a session, which says when it was marked and not when it was read
                Finished = context.AppUserReadingSessionActivityData
                    .Where(a => a.ChapterId == p.ChapterId && a.ReadingSession.AppUserId == userId && !a.ReadingSession.IsGenerated)
                    .Where(a => a.EndPage >= p.Chapter.Pages)
                    .Max(a => (DateTime?) (a.EndTime ?? a.StartTime))
            })
            .ToListAsync(ct);

        // Saving progress twice at once can leave two rows
        return books.OrderByDescending(b => b.PagesRead).DistinctBy(b => b.ChapterId).ToList();
    }

    public async Task<IList<HighlightDto>> GetHighlightsAsync(int userId, CancellationToken ct = default)
    {
        var libraryIds = await context.Library
            .GetUserLibraries(userId)
            .ToListAsync(ct);

        return await context.AppUserAnnotation
            .Where(a => a.AppUserId == userId && !string.IsNullOrWhiteSpace(a.SelectedText))
            .Where(a => libraryIds.Contains(a.Chapter.Volume.Series.LibraryId))
            .Where(a => a.Chapter.Volume.Series.Library.Type == LibraryType.Book || a.Chapter.Volume.Series.Library.Type == LibraryType.LightNovel)
            .OrderBy(a => a.CreatedUtc)
            .ThenBy(a => a.Id)
            .Select(a => new HighlightDto
            {
                Id = a.Id,
                ChapterId = a.ChapterId,
                Text = a.SelectedText,
                Comment = a.CommentPlainText,
                Created = a.Created,
                PageNumber = a.PageNumber,
                XPath = a.XPath
            })
            .ToListAsync(ct);
    }

    public async Task<UserRatingsDto> GetRatingsAsync(int userId, int seriesId, CancellationToken ct = default)
    {
        var series = await context.AppUserRating
            .Where(r => r.AppUserId == userId && r.SeriesId == seriesId && r.HasBeenRated)
            .Select(r => new { r.SeriesId, r.Rating })
            .ToListAsync(ct);
        var chapters = await context.AppUserChapterRating
            .Where(r => r.AppUserId == userId && r.SeriesId == seriesId && r.HasBeenRated)
            .Select(r => new { r.ChapterId, r.Rating })
            .ToListAsync(ct);

        return new UserRatingsDto(
            series.DistinctBy(r => r.SeriesId).ToDictionary(r => r.SeriesId, r => r.Rating),
            chapters.DistinctBy(r => r.ChapterId).ToDictionary(r => r.ChapterId, r => r.Rating));
    }

    public async Task SetSeriesRatingAsync(int userId, int seriesId, float rating, CancellationToken ct = default)
    {
        var updated = await context.AppUserRating
            .Where(r => r.AppUserId == userId && r.SeriesId == seriesId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Rating, rating)
                .SetProperty(r => r.HasBeenRated, true)
                .SetProperty(r => r.LastModified, DateTime.Now)
                .SetProperty(r => r.LastModifiedUtc, DateTime.UtcNow), ct);
        if (updated > 0) return;

        context.AppUserRating.Add(new AppUserRating { AppUserId = userId, SeriesId = seriesId, Rating = rating, HasBeenRated = true });
        await context.SaveChangesAsync(ct);
    }

    public async Task SetChapterRatingAsync(int userId, int seriesId, int chapterId, float rating, CancellationToken ct = default)
    {
        var updated = await context.AppUserChapterRating
            .Where(r => r.AppUserId == userId && r.ChapterId == chapterId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Rating, rating)
                .SetProperty(r => r.HasBeenRated, true)
                .SetProperty(r => r.LastModified, DateTime.Now)
                .SetProperty(r => r.LastModifiedUtc, DateTime.UtcNow), ct);
        if (updated > 0) return;

        context.AppUserChapterRating.Add(new AppUserChapterRating { AppUserId = userId, SeriesId = seriesId, ChapterId = chapterId, Rating = rating, HasBeenRated = true });
        await context.SaveChangesAsync(ct);
    }

    public async Task<SeriesWebLinksDto> GetWebLinksAsync(int seriesId, CancellationToken ct = default)
    {
        var series = await context.SeriesMetadata
            .Where(m => m.SeriesId == seriesId)
            .Select(m => m.WebLinks)
            .FirstOrDefaultAsync(ct);
        var chapters = await context.Chapter
            .Where(c => c.Volume.SeriesId == seriesId)
            .Select(c => new { c.Id, c.WebLinks })
            .ToDictionaryAsync(c => c.Id, c => c.WebLinks, ct);

        return new SeriesWebLinksDto(series ?? string.Empty, chapters);
    }

    public Task SetSeriesWebLinksAsync(int seriesId, string webLinks, CancellationToken ct = default)
    {
        return context.SeriesMetadata
            .Where(m => m.SeriesId == seriesId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.WebLinks, webLinks), ct);
    }

    public Task SetChapterWebLinksAsync(int chapterId, string webLinks, CancellationToken ct = default)
    {
        return context.Chapter
            .Where(c => c.Id == chapterId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.WebLinks, webLinks), ct);
    }

    public async Task<SeriesGenresDto> GetGenresAsync(int seriesId, CancellationToken ct = default)
    {
        var series = await context.SeriesMetadata
            .Where(m => m.SeriesId == seriesId)
            .Select(m => new GenresDto(m.Genres.Select(g => g.Title).ToList(), m.GenresLocked))
            .FirstOrDefaultAsync(ct);
        var chapters = await context.Chapter
            .Where(c => c.Volume.SeriesId == seriesId)
            .Select(c => new { c.Id, Genres = new GenresDto(c.Genres.Select(g => g.Title).ToList(), c.GenresLocked) })
            .ToDictionaryAsync(c => c.Id, c => c.Genres, ct);

        return new SeriesGenresDto(series ?? new GenresDto([], false), chapters);
    }

    public async Task SetSeriesGenresAsync(int seriesId, IList<string> genres, bool isLocked, CancellationToken ct = default)
    {
        var metadata = await context.SeriesMetadata.Include(m => m.Genres).FirstOrDefaultAsync(m => m.SeriesId == seriesId, ct);
        if (metadata == null) return;

        metadata.Genres = await GetOrAddGenresAsync(genres, ct);
        await context.SaveChangesAsync(ct);
        await context.SeriesMetadata
            .Where(m => m.SeriesId == seriesId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.GenresLocked, isLocked), ct);
    }

    public async Task SetChapterGenresAsync(int chapterId, IList<string> genres, bool isLocked, CancellationToken ct = default)
    {
        var chapter = await context.Chapter.Include(c => c.Genres).FirstOrDefaultAsync(c => c.Id == chapterId, ct);
        if (chapter == null) return;

        chapter.Genres = await GetOrAddGenresAsync(genres, ct);
        await context.SaveChangesAsync(ct);
        // Not on the entity, as that would count as a change of the chapter
        await context.Chapter
            .Where(c => c.Id == chapterId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.GenresLocked, isLocked), ct);
    }

    private async Task<List<Genre>> GetOrAddGenresAsync(IList<string> titles, CancellationToken ct)
    {
        var normalizedTitles = titles.Select(t => t.ToNormalized()).ToList();
        var genres = await context.Genre.Where(g => normalizedTitles.Contains(g.NormalizedTitle)).ToListAsync(ct);
        var missing = titles
            .Where(t => !genres.Exists(g => g.NormalizedTitle == t.ToNormalized()))
            .Select(t => new GenreBuilder(t).Build())
            .ToList();
        context.Genre.AddRange(missing);
        // One written differently, like "self help", would keep that title everywhere
        foreach (var genre in genres)
        {
            genre.Title = titles.First(t => t.ToNormalized() == genre.NormalizedTitle);
        }

        return [.. genres, .. missing];
    }
}
