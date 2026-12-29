using System;

namespace Kavita.Models.DTOs.Hardcover;

/// <summary>
/// How sending highlights to Hardcover went
/// </summary>
public sealed record HardcoverHighlightsDto
{
    public required DateTime RunUtc { get; init; }
    public required HardcoverShelfResult Result { get; init; }
    public int AddedCount { get; init; }
    public int UpdatedCount { get; init; }
    public int RemovedCount { get; init; }
}
