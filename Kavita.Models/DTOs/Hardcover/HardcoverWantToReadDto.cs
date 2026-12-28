using System;

namespace Kavita.Models.DTOs.Hardcover;

/// <summary>
/// How a sync of Want to Read went
/// </summary>
public sealed record HardcoverWantToReadDto
{
    public required DateTime RunUtc { get; init; }
    public required HardcoverShelfResult Result { get; init; }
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
