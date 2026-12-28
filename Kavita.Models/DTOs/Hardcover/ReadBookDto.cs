using System;

namespace Kavita.Models.DTOs.Hardcover;

/// <summary>
/// A library book the user has started or finished
/// </summary>
public sealed record ReadBookDto
{
    public required int ChapterId { get; init; }
    public required int PagesRead { get; init; }
    public required int Pages { get; init; }
    public required DateTime Started { get; init; }
    /// <summary>
    /// When the user last read to the end. Null when they did not, also for a book that was only marked as read
    /// </summary>
    public required DateTime? Finished { get; init; }
}
