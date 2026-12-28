using System.Collections.Generic;

namespace Kavita.Models.DTOs.Hardcover;

/// <summary>
/// The web links of a series and its books, each separated by commas
/// </summary>
/// <param name="Series"></param>
/// <param name="Chapters">By Chapter Id</param>
public sealed record SeriesWebLinksDto(string Series, Dictionary<int, string> Chapters);
