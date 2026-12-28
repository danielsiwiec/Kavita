namespace Kavita.Models.DTOs.Progress;

/// <summary>
/// How far the user really is in a chapter. Pages of an EPUB are its files, which can be a line or half of the book
/// </summary>
public sealed record BookProgressDto
{
    public required int SeriesId { get; init; }
    public required int VolumeId { get; init; }
    public required int ChapterId { get; init; }
    public required int PagesRead { get; init; }
    public required int Pages { get; init; }
    /// <summary>
    /// Between 0 and 1. Never 1, as only chapters in progress have one
    /// </summary>
    public required float Percentage { get; init; }
}
