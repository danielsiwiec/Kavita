using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.DTOs.Goodreads;

namespace Kavita.API.Services;

/// <summary>
/// Brings ratings, genres and Want to Read from Goodreads, and tells what the user has to do there to have the same shelves as in Kavita
/// </summary>
public interface IGoodreadsSyncService
{
    Task<GoodreadsSyncDto> GetStatus(CancellationToken ct = default);

    /// <summary>
    /// Looks up new books, and syncs what is turned on. Original genres come back when their sync is turned off.
    /// The first run can take half an hour, so run it in the background. Does nothing when it is already running
    /// </summary>
    Task Sync(CancellationToken ct = default);

    /// <summary>
    /// What the user did in Kavita that is not on Goodreads yet, by the shelves the last sync saw
    /// </summary>
    Task<GoodreadsChangesDto> GetChanges(CancellationToken ct = default);

    /// <summary>
    /// The changes that Goodreads can import, as the CSV file it takes
    /// </summary>
    Task<string> GetImportFile(CancellationToken ct = default);

    /// <summary>
    /// Hides a change the user does not want to make
    /// </summary>
    Task<GoodreadsChangesDto> Ignore(IgnoreGoodreadsChangeDto change, CancellationToken ct = default);

    /// <summary>
    /// Shows all hidden changes again
    /// </summary>
    Task<GoodreadsChangesDto> StopIgnoring(CancellationToken ct = default);
}
