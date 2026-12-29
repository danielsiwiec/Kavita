using System.Collections.Generic;

namespace Kavita.Models.DTOs.Hardcover;
#nullable enable

/// <summary>
/// A single book in a Kavita library, with what is needed to find it on Hardcover or Goodreads
/// </summary>
public sealed record LibraryBookDto
{
    public required int SeriesId { get; init; }
    public int ChapterId { get; init; }
    public required string SeriesName { get; init; }
    public string? Title { get; init; }
    public string? WebLinks { get; init; }
    public string? Isbn { get; init; }
    public IList<string> Authors { get; init; } = [];
    /// <summary>
    /// The user has read the book to the end
    /// </summary>
    public bool IsFinished { get; init; }
}
