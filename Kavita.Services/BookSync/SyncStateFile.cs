using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Kavita.API.Services;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.BookSync;

/// <summary>
/// Keeps the state of a sync as JSON in the config directory. A table would need a migration, which would conflict with
/// upstream's on every rebase
/// </summary>
public abstract class SyncStateFile<TState>(string fileName, IDirectoryService directoryService, ILogger logger) where TState : BookSyncState, new()
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _path = Path.Join(directoryService.ConfigDirectory, fileName);

    public async Task<TState> Load(CancellationToken ct)
    {
        var file = directoryService.FileSystem.File;
        if (!file.Exists(_path)) return new TState();

        try
        {
            return JsonSerializer.Deserialize<TState>(await file.ReadAllTextAsync(_path, ct)) ?? new TState();
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "{File} is unreadable, starting over. What earlier syncs wrote will no longer be recognized", _path);
            return new TState();
        }
    }

    public async Task Save(TState state, CancellationToken ct)
    {
        var file = directoryService.FileSystem.File;
        var tempFile = _path + ".tmp";

        await file.WriteAllTextAsync(tempFile, JsonSerializer.Serialize(state, JsonOptions), ct);
        file.Move(tempFile, _path, true);
    }
}
