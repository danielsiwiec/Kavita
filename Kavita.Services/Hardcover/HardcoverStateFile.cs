using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Services;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Hardcover;

/// <summary>
/// Keeps the state of the sync as JSON in the config directory. A table would need a migration, which would conflict with
/// upstream's on every rebase
/// </summary>
public sealed class HardcoverStateFile(IDirectoryService directoryService, ILogger<HardcoverStateFile> logger)
{
    public const string FileName = "hardcover-sync.json";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _path = Path.Join(directoryService.ConfigDirectory, FileName);

    public async Task<HardcoverSyncState> Load(CancellationToken ct)
    {
        var file = directoryService.FileSystem.File;
        if (!file.Exists(_path)) return new HardcoverSyncState();

        try
        {
            return JsonSerializer.Deserialize<HardcoverSyncState>(await file.ReadAllTextAsync(_path, ct)) ?? new HardcoverSyncState();
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "{File} is unreadable, starting over. What earlier syncs wrote will no longer be recognized", _path);
            return new HardcoverSyncState();
        }
    }

    public async Task Save(HardcoverSyncState state, CancellationToken ct)
    {
        var file = directoryService.FileSystem.File;
        var tempFile = _path + ".tmp";

        await file.WriteAllTextAsync(tempFile, JsonSerializer.Serialize(state, JsonOptions), ct);
        file.Move(tempFile, _path, true);
    }
}
