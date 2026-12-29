using System;

namespace Kavita.Models.DTOs.Hardcover;
#nullable enable

/// <summary>
/// What to sync
/// </summary>
/// <param name="SyncRatings">Ratings and links</param>
/// <param name="SyncGenres"></param>
/// <param name="SyncWantToRead">In both directions</param>
/// <param name="SyncProgress">Only from Kavita to Hardcover</param>
/// <param name="SyncHighlights">Only from Kavita to Hardcover</param>
public sealed record HardcoverSyncSettingsDto(bool SyncRatings, bool SyncGenres, bool SyncWantToRead, bool SyncProgress, bool SyncHighlights);

public sealed record HardcoverSyncDto
{
    public required HardcoverSyncSettingsDto Settings { get; init; }
    public required bool IsRunning { get; init; }
    /// <summary>
    /// Null when no run has ended yet
    /// </summary>
    public required DateTime? LastRunUtc { get; init; }
    /// <summary>
    /// The last run gave up on looking up books, because Hardcover could not be read
    /// </summary>
    public required bool HasFailed { get; init; }
    public required int BookCount { get; init; }
    /// <summary>
    /// Books that were looked up, now or by an earlier run
    /// </summary>
    public required int CheckedCount { get; init; }
    public required int FoundCount { get; init; }
    /// <summary>
    /// Books that have a rating on Hardcover
    /// </summary>
    public required int RatedCount { get; init; }
    /// <summary>
    /// Books that have the genres from Hardcover now
    /// </summary>
    public required int GenreCount { get; init; }
    /// <summary>
    /// Null when it was never synced
    /// </summary>
    public required HardcoverWantToReadDto? WantToRead { get; init; }
    /// <summary>
    /// The last run that sent progress, or failed to. Null when there was none
    /// </summary>
    public required HardcoverProgressDto? Progress { get; init; }
    /// <summary>
    /// Quotes on Hardcover that came from Kavita
    /// </summary>
    public required int HighlightCount { get; init; }
    /// <summary>
    /// The last run that sent highlights, or failed to. Null when there was none
    /// </summary>
    public required HardcoverHighlightsDto? Highlights { get; init; }
}
