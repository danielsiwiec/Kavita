using System;

namespace Kavita.Models.DTOs.Hardcover;

/// <summary>
/// How sending the reading progress to Hardcover went
/// </summary>
public sealed record HardcoverProgressDto
{
    public required DateTime RunUtc { get; init; }
    public required HardcoverShelfResult Result { get; init; }
    /// <summary>
    /// Books that became Currently Reading
    /// </summary>
    public int StartedCount { get; init; }
    /// <summary>
    /// Books that already were, and are further along now
    /// </summary>
    public int UpdatedCount { get; init; }
    /// <summary>
    /// Books that became Read
    /// </summary>
    public int FinishedCount { get; init; }
}
