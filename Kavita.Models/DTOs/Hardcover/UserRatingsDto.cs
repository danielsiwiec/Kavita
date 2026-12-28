using System.Collections.Generic;

namespace Kavita.Models.DTOs.Hardcover;

/// <summary>
/// The ratings a user has on a series and its books
/// </summary>
/// <param name="Series">By Series Id</param>
/// <param name="Chapters">By Chapter Id</param>
public sealed record UserRatingsDto(Dictionary<int, float> Series, Dictionary<int, float> Chapters);
