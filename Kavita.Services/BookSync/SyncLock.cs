using System.Threading;

namespace Kavita.Services.BookSync;

/// <summary>
/// Held while a sync changes the library or its state, as the ones with Hardcover and Goodreads take over what the other wrote
/// </summary>
internal static class SyncLock
{
    public static readonly SemaphoreSlim Instance = new(1, 1);
}
