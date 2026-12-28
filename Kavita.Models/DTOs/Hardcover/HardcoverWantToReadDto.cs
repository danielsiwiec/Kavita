using System;

namespace Kavita.Models.DTOs.Hardcover;

public enum HardcoverWantToReadResult
{
    Success = 0,
    /// <summary>
    /// Hardcover showed no books at all, although it did before, so nothing was changed
    /// </summary>
    EmptyLibrary = 1,
    /// <summary>
    /// Hardcover could not be read or changed. The next run continues from there
    /// </summary>
    Failed = 2,
    /// <summary>
    /// The key works, but may not read or change the shelf
    /// </summary>
    MissingPermission = 3
}

/// <summary>
/// How a sync of Want to Read went
/// </summary>
public sealed record HardcoverWantToReadDto
{
    public required DateTime RunUtc { get; init; }
    public required HardcoverWantToReadResult Result { get; init; }
    public int ShelfCount { get; init; }
    /// <summary>
    /// Shelved books that are in the library
    /// </summary>
    public int MatchCount { get; init; }
    public int AddedToKavita { get; init; }
    public int RemovedFromKavita { get; init; }
    public int AddedToHardcover { get; init; }
    public int RemovedFromHardcover { get; init; }
}
