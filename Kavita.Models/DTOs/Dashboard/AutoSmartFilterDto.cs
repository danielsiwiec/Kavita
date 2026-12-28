using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Kavita.Models.DTOs.Dashboard;

/// <summary>
/// Whether Kavita manages the smart filters of a user, with one for each of the most popular genres
/// </summary>
public sealed record AutoSmartFilterDto
{
    public const int MaxCount = 50;

    public bool IsEnabled { get; init; }
    [Range(1, MaxCount)]
    public int Count { get; init; } = 10;
}

/// <remarks>Saved as JSON in a server setting, so every field needs a default</remarks>
public sealed record AutoSmartFilterSettingsDto
{
    /// <summary>
    /// By User Id, like the smart filters themselves
    /// </summary>
    public Dictionary<int, AutoSmartFilterDto> Users { get; init; } = [];
}
