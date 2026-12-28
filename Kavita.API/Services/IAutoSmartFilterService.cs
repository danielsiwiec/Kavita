using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.DTOs.Dashboard;

namespace Kavita.API.Services;

/// <summary>
/// Keeps one smart filter for each of the most popular genres, instead of those the user made
/// </summary>
public interface IAutoSmartFilterService
{
    Task<AutoSmartFilterDto> GetSettings(int userId, CancellationToken ct = default);

    /// <summary>
    /// While this is on, the user can't add, change or delete smart filters
    /// </summary>
    Task<bool> IsEnabled(int userId, CancellationToken ct = default);

    /// <summary>
    /// Turning it on deletes the smart filters the user has. Turning it off leaves the current ones to the user
    /// </summary>
    Task UpdateSettings(int userId, AutoSmartFilterDto settings, CancellationToken ct = default);

    /// <summary>
    /// Brings the smart filters of everyone who turned it on up to date with the genres
    /// </summary>
    Task RefreshAll(CancellationToken ct = default);
}
