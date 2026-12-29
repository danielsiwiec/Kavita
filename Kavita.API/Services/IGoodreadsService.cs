using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.DTOs.Goodreads;

namespace Kavita.API.Services;

/// <summary>
/// Holds the profile and switches of the sync with Goodreads
/// </summary>
public interface IGoodreadsService
{
    /// <summary>
    /// The saved profile, without asking Goodreads
    /// </summary>
    Task<GoodreadsProfileDto> GetProfile(CancellationToken ct = default);

    /// <summary>
    /// Replaces the profile, but only with one whose shelves are public. An empty one removes it
    /// </summary>
    Task<GoodreadsProfileDto> UpdateProfile(string profile, CancellationToken ct = default);

    /// <summary>
    /// Turning ratings or genres on turns them off for Hardcover
    /// </summary>
    Task UpdateSyncSettings(GoodreadsSyncSettingsDto dto, CancellationToken ct = default);
}
