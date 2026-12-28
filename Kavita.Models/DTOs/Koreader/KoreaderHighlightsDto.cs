using System.Collections.Generic;

namespace Kavita.Models.DTOs.Koreader;
#nullable enable

/// <summary>
/// What changed in the highlights of one book since the device last sent them
/// </summary>
public sealed record KoreaderHighlightsDto
{
    /// <summary>
    /// This is the Koreader hash of the book. It is used to identify the book.
    /// </summary>
    public required string Document { get; set; }
    /// <summary>
    /// New and changed highlights
    /// </summary>
    public IList<KoreaderHighlightDto> Highlights { get; set; } = [];
    /// <summary>
    /// <see cref="KoreaderHighlightDto.Id"/> of the highlights that were deleted on the device
    /// </summary>
    public IList<string> Deleted { get; set; } = [];
}

public sealed record KoreaderHighlightDto
{
    /// <summary>
    /// When it was made, which KOReader never changes
    /// </summary>
    public required string Id { get; set; }
    /// <summary>
    /// KOReader's position of the first character, like /body/DocFragment[12]/body/div/p[3]/text().57
    /// </summary>
    public required string Start { get; set; }
    public required string Text { get; set; }
    public string? Note { get; set; }
    /// <summary>
    /// If not, a comment written in Kavita stays
    /// </summary>
    public bool NoteChanged { get; set; }
    /// <summary>
    /// Name of the color in KOReader, like yellow
    /// </summary>
    public string? Color { get; set; }
    /// <summary>
    /// Title in the table of contents
    /// </summary>
    public string? Chapter { get; set; }
    /// <summary>
    /// Unix seconds. Lua has no whole numbers, so it can come with a decimal point
    /// </summary>
    public double? Created { get; set; }
}

public sealed record KoreaderHighlightsResultDto
{
    public int Saved { get; set; }
    public int Deleted { get; set; }
    /// <summary>
    /// Of the saved ones, how many Kavita can only list, because their text is not in the book as Kavita reads it
    /// </summary>
    public int NotInText { get; set; }
}
