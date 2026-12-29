using Kavita.API.Services;
using Kavita.Services.BookSync;
using Microsoft.Extensions.Logging;

namespace Kavita.Services.Goodreads;

public sealed class GoodreadsStateFile(IDirectoryService directoryService, ILogger<GoodreadsStateFile> logger)
    : SyncStateFile<GoodreadsSyncState>(FileName, directoryService, logger)
{
    public const string FileName = "goodreads-sync.json";
}
