using System.Collections.Generic;

namespace Kavita.Models.DTOs.Hardcover;

/// <summary>
/// What Want to Read had in common in Kavita and on Hardcover after the last sync. Whatever one side misses since then was
/// removed there, and anything else is new
/// </summary>
/// <remarks>
/// Saved as JSON in a server setting, so every field needs a default. Unlike the rest of the sync's state it is in the database,
/// or restoring a backup of that would look like the user had removed series, and take them off the shelf
/// </remarks>
public sealed record HardcoverSharedShelfDto
{
    public int KavitaUserId { get; init; }
    public int HardcoverUserId { get; init; }
    public List<ShelvedBookDto> Books { get; init; } = [];
}

/// <param name="SeriesId">On Want to Read in Kavita</param>
/// <param name="BookId">Of a book in that series, on Hardcover</param>
public sealed record ShelvedBookDto(int SeriesId, int BookId);
