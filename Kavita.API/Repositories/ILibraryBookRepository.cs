using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.DTOs.Hardcover;

namespace Kavita.API.Repositories;

public interface ILibraryBookRepository
{
    /// <summary>
    /// Every book in the Book and Light Novel libraries the user has access to, those of a series together and in reading order
    /// </summary>
    Task<IList<LibraryBookDto>> GetBooksForUserAsync(int userId, CancellationToken ct = default);

    /// <summary>
    /// Those of <see cref="GetBooksForUserAsync"/> the user has started or finished
    /// </summary>
    Task<IList<ReadBookDto>> GetReadBooksAsync(int userId, CancellationToken ct = default);

    /// <summary>
    /// What the user highlighted in those of <see cref="GetBooksForUserAsync"/>, the oldest first
    /// </summary>
    Task<IList<HighlightDto>> GetHighlightsAsync(int userId, CancellationToken ct = default);

    Task<UserRatingsDto> GetRatingsAsync(int userId, int seriesId, CancellationToken ct = default);

    /// <summary>
    /// Saves right away. A review the user wrote is kept
    /// </summary>
    Task SetSeriesRatingAsync(int userId, int seriesId, float rating, CancellationToken ct = default);

    /// <inheritdoc cref="SetSeriesRatingAsync"/>
    Task SetChapterRatingAsync(int userId, int seriesId, int chapterId, float rating, CancellationToken ct = default);

    Task<SeriesWebLinksDto> GetWebLinksAsync(int seriesId, CancellationToken ct = default);

    /// <summary>
    /// Saves right away
    /// </summary>
    Task SetSeriesWebLinksAsync(int seriesId, string webLinks, CancellationToken ct = default);

    /// <inheritdoc cref="SetSeriesWebLinksAsync"/>
    Task SetChapterWebLinksAsync(int chapterId, string webLinks, CancellationToken ct = default);

    Task<SeriesGenresDto> GetGenresAsync(int seriesId, CancellationToken ct = default);

    /// <summary>
    /// Saves right away, and adds genres that don't exist yet. Scans leave locked genres alone
    /// </summary>
    Task SetSeriesGenresAsync(int seriesId, IList<string> genres, bool isLocked, CancellationToken ct = default);

    /// <inheritdoc cref="SetSeriesGenresAsync"/>
    Task SetChapterGenresAsync(int chapterId, IList<string> genres, bool isLocked, CancellationToken ct = default);
}
