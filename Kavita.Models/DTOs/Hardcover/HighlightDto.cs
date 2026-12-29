using System;

namespace Kavita.Models.DTOs.Hardcover;
#nullable enable

/// <summary>
/// A passage the user highlighted in a library book
/// </summary>
public sealed record HighlightDto
{
    /// <summary>
    /// Of the annotation
    /// </summary>
    public required int Id { get; init; }
    public required int ChapterId { get; init; }
    public required string Text { get; init; }
    /// <summary>
    /// The user's note about it, without formatting
    /// </summary>
    public string? Comment { get; init; }
    public required DateTime Created { get; init; }
    public required int PageNumber { get; init; }
    public required string XPath { get; init; }
}
