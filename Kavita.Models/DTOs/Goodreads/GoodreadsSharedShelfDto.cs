using System.Collections.Generic;
using Kavita.Models.DTOs.Hardcover;

namespace Kavita.Models.DTOs.Goodreads;

/// <summary>
/// What Want to Read had in common in Kavita and on Goodreads after the last sync, see <see cref="HardcoverSharedShelfDto"/>
/// </summary>
/// <remarks>Saved as JSON in a server setting, so every field needs a default</remarks>
public sealed record GoodreadsSharedShelfDto
{
    public int KavitaUserId { get; init; }
    public int GoodreadsUserId { get; init; }
    public List<ShelvedBookDto> Books { get; init; } = [];
}
