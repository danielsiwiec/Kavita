namespace Kavita.Models.DTOs.Goodreads;

/// <remarks>Saved as JSON in a server setting, so every field needs a default</remarks>
public sealed record GoodreadsSettingsDto
{
    /// <summary>
    /// The number in the address of the user's profile. 0 when there is none
    /// </summary>
    public int UserId { get; init; }
    /// <summary>
    /// Fill ratings with the average on Goodreads, and link to the books there
    /// </summary>
    public bool SyncRatings { get; init; }
    /// <summary>
    /// Replace the genres of books with those on Goodreads
    /// </summary>
    public bool SyncGenres { get; init; }
    /// <summary>
    /// Follow the Want to Read shelf in Kavita, and list what is missing there
    /// </summary>
    public bool SyncWantToRead { get; init; }
    /// <summary>
    /// List the books the user started or finished in Kavita, but not on Goodreads
    /// </summary>
    public bool SyncProgress { get; init; }
}

/// <summary>
/// What to sync
/// </summary>
/// <param name="SyncRatings">Ratings and links</param>
/// <param name="SyncGenres"></param>
/// <param name="SyncWantToRead"></param>
/// <param name="SyncProgress"></param>
public sealed record GoodreadsSyncSettingsDto(bool SyncRatings, bool SyncGenres, bool SyncWantToRead, bool SyncProgress);
