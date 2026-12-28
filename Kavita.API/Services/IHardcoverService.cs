using System.Threading;
using System.Threading.Tasks;
using Kavita.Models.DTOs.Hardcover;

namespace Kavita.API.Services;

/// <summary>
/// Holds the API key for the Hardcover catalog. Not related to the Hardcover connection of Kavita+
/// </summary>
public interface IHardcoverService
{
    /// <remarks>Includes the key, so this is only for the server itself</remarks>
    Task<HardcoverSettingsDto> GetSettings(CancellationToken ct = default);

    Task UpdateSyncSettings(HardcoverSyncSettingsDto dto, CancellationToken ct = default);

    /// <summary>
    /// Whether there is a key, without asking Hardcover
    /// </summary>
    Task<HardcoverKeyDto> GetKey(CancellationToken ct = default);

    /// <summary>
    /// Replaces the key, but only with one Hardcover accepts. An empty one removes it
    /// </summary>
    Task<HardcoverKeyDto> UpdateKey(string apiKey, CancellationToken ct = default);

    /// <summary>
    /// Asks Hardcover whether the saved key still works
    /// </summary>
    Task<HardcoverKeyDto> CheckKey(CancellationToken ct = default);
}
