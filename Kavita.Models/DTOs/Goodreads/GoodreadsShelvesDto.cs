using System;

namespace Kavita.Models.DTOs.Goodreads;

public enum GoodreadsShelvesResult
{
    Success = 0,
    /// <summary>
    /// The shelves have more books than Goodreads shows, so nothing was removed in Kavita
    /// </summary>
    Incomplete = 1,
    /// <summary>
    /// Goodreads showed no books at all, although it did before, so nothing was changed
    /// </summary>
    Empty = 2,
    /// <summary>
    /// Goodreads could not be read, or the profile is no longer public
    /// </summary>
    Failed = 3
}

/// <summary>
/// How reading the shelves on Goodreads went
/// </summary>
public sealed record GoodreadsShelvesDto
{
    public required DateTime RunUtc { get; init; }
    public required GoodreadsShelvesResult Result { get; init; }
    /// <summary>
    /// Books on Want to Read
    /// </summary>
    public int ShelfCount { get; init; }
    /// <summary>
    /// Those of them that are in the library
    /// </summary>
    public int MatchCount { get; init; }
    public int AddedToKavita { get; init; }
    public int RemovedFromKavita { get; init; }
}
