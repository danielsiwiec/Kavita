using Kavita.Models.Attributes;
using Kavita.Models.Entities.Enums;

namespace Kavita.Models.DTOs.Hardcover;
#nullable enable

/// <remarks>Saved as JSON in a server setting, so every field needs a default. Holds a secret, so it never leaves the server</remarks>
public sealed record HardcoverSettingsDto
{
    /// <summary>
    /// Empty when there is none
    /// </summary>
    [ExportScrub(ExportScrubKind.Random)]
    public string ApiKey { get; set; } = string.Empty;
    /// <summary>
    /// Fill ratings with the average on Hardcover, and link to the books there
    /// </summary>
    public bool SyncRatings { get; set; }
    /// <summary>
    /// Replace the genres of books with those on Hardcover
    /// </summary>
    public bool SyncGenres { get; set; }
    /// <summary>
    /// Keep Want to Read the same in Kavita and on Hardcover, in both directions
    /// </summary>
    public bool SyncWantToRead { get; set; }
    /// <summary>
    /// Tell Hardcover which books the user is reading, how far they are, and which they finished
    /// </summary>
    public bool SyncProgress { get; set; }
    /// <summary>
    /// Add what the user highlights to the reading journal on Hardcover
    /// </summary>
    public bool SyncHighlights { get; set; }
}
