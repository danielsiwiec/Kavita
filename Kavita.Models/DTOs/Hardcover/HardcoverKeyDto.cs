namespace Kavita.Models.DTOs.Hardcover;
#nullable enable

public enum HardcoverKeyStatus
{
    /// <summary>
    /// No key is saved
    /// </summary>
    Missing = 0,
    /// <summary>
    /// A key is saved, but was not checked just now
    /// </summary>
    Saved = 1,
    /// <summary>
    /// Hardcover just accepted the key
    /// </summary>
    Accepted = 2,
    /// <summary>
    /// The key is wrong, expired or revoked
    /// </summary>
    Rejected = 3,
    /// <summary>
    /// The key works, but may not search the catalog
    /// </summary>
    MissingPermission = 4,
    /// <summary>
    /// Hardcover could not be reached or gave an unexpected answer, so nothing is known about the key
    /// </summary>
    Unreachable = 5
}

/// <summary>
/// What is known about the key. Never contains the key itself
/// </summary>
public sealed record HardcoverKeyDto(bool HasKey, HardcoverKeyStatus Status);

public sealed record UpdateHardcoverKeyDto
{
    public string ApiKey { get; set; } = string.Empty;
}
