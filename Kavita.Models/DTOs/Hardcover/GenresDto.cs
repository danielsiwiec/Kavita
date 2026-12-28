using System.Collections.Generic;

namespace Kavita.Models.DTOs.Hardcover;

/// <param name="Titles"></param>
/// <param name="IsLocked">Scans leave the genres alone</param>
public sealed record GenresDto(IList<string> Titles, bool IsLocked);

/// <param name="Series"></param>
/// <param name="Chapters">By Chapter Id</param>
public sealed record SeriesGenresDto(GenresDto Series, Dictionary<int, GenresDto> Chapters);
