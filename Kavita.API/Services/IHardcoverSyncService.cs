using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.DTOs.Hardcover;

namespace Kavita.API.Services;

/// <summary>
/// Brings ratings and genres from Hardcover, keeps Want to Read the same there and in Kavita, and sends the reading progress and highlights there
/// </summary>
public interface IHardcoverSyncService
{
    Task<HardcoverSyncDto> GetStatus(CancellationToken ct = default);

    /// <summary>
    /// Looks up new books, and syncs what is turned on. Original genres come back when their sync is turned off.
    /// The first run takes minutes, so run it in the background. Does nothing when it is already running
    /// </summary>
    Task Sync(CancellationToken ct = default);

    /// <summary>
    /// Only sends the reading progress and highlights, as far as that is turned on. Asks Hardcover for nothing when there are no new ones, so it can run often
    /// </summary>
    Task SyncReading(CancellationToken ct = default);
}
