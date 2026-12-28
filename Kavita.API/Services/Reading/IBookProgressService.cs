using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.DTOs.Progress;
using Kavita.Models.Entities;

namespace Kavita.API.Services.Reading;

/// <summary>
/// Tells how far the user is in a book by its text, or by what the reading device sent
/// </summary>
public interface IBookProgressService
{
    /// <summary>
    /// The chapters the user is reading. Those without a better percentage than their pages are left out
    /// </summary>
    Task<IList<BookProgressDto>> GetInProgress(int userId, CancellationToken ct = default);

    /// <summary>
    /// Null when there is nothing better than the pages
    /// </summary>
    Task<float?> GetPercentage(ProgressDto progress, int userId, MangaFile file, CancellationToken ct = default);

    /// <summary>
    /// Keeps the percentage a device sent, for as long as the user stays at that position
    /// </summary>
    Task SavePercentage(ProgressDto progress, int userId, float percentage, CancellationToken ct = default);
}
