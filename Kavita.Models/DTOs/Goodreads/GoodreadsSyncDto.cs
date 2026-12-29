using System;

#nullable enable

namespace Kavita.Models.DTOs.Goodreads;

public sealed record GoodreadsSyncDto
{
    public required GoodreadsSyncSettingsDto Settings { get; init; }
    public required bool IsRunning { get; init; }
    /// <summary>
    /// Null when no run has ended yet
    /// </summary>
    public required DateTime? LastRunUtc { get; init; }
    /// <summary>
    /// The last run could not look up all books, because Goodreads could not be read
    /// </summary>
    public required bool HasFailed { get; init; }
    /// <summary>
    /// Books that have to be looked up. All of them for ratings and genres, otherwise only those the user reads or wants to
    /// </summary>
    public required int BookCount { get; init; }
    /// <summary>
    /// Books that were looked up, now or by an earlier run
    /// </summary>
    public required int CheckedCount { get; init; }
    public required int FoundCount { get; init; }
    /// <summary>
    /// Books that have a rating on Goodreads
    /// </summary>
    public required int RatedCount { get; init; }
    /// <summary>
    /// Books that have the genres from Goodreads now
    /// </summary>
    public required int GenreCount { get; init; }
    /// <summary>
    /// Null when they were never read
    /// </summary>
    public required GoodreadsShelvesDto? Shelves { get; init; }
}
