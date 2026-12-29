using System;
using System.Collections.Generic;

#nullable enable

namespace Kavita.Models.DTOs.Goodreads;

public enum GoodreadsChangeKind
{
    WantToRead = 0,
    CurrentlyReading = 1,
    Read = 2,
    /// <summary>
    /// Take it off Want to Read
    /// </summary>
    Remove = 3
}

/// <summary>
/// Something the user did in Kavita that is still to be done on Goodreads. Only the user can change shelves there
/// </summary>
public sealed record GoodreadsChangeDto
{
    /// <summary>
    /// On Goodreads
    /// </summary>
    public required int BookId { get; init; }
    public required GoodreadsChangeKind Kind { get; init; }
    public required string Title { get; init; }
    public required string? Author { get; init; }
    /// <summary>
    /// Where to do it
    /// </summary>
    public required string Url { get; init; }
    /// <summary>
    /// Null when the book is not finished, or was only marked as read
    /// </summary>
    public DateOnly? FinishedOn { get; init; }
    /// <summary>
    /// Goodreads can only import books with one
    /// </summary>
    public string? Isbn { get; init; }
}

public sealed record IgnoreGoodreadsChangeDto(int BookId, GoodreadsChangeKind Kind);

/// <param name="Changes">Those left to do</param>
/// <param name="IgnoredCount">Those the user hid</param>
public sealed record GoodreadsChangesDto(IList<GoodreadsChangeDto> Changes, int IgnoredCount);
