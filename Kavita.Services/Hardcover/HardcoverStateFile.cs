using Kavita.API.Services;
using Kavita.Services.BookSync;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Hardcover;

public sealed class HardcoverStateFile(IDirectoryService directoryService, ILogger<HardcoverStateFile> logger)
    : SyncStateFile<HardcoverSyncState>(FileName, directoryService, logger)
{
    public const string FileName = "hardcover-sync.json";
}
