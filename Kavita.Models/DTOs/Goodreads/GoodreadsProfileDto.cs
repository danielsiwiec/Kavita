namespace Kavita.Models.DTOs.Goodreads;

public enum GoodreadsProfileStatus
{
    /// <summary>
    /// No profile is saved
    /// </summary>
    Missing = 0,
    /// <summary>
    /// A profile is saved, but was not checked just now
    /// </summary>
    Saved = 1,
    /// <summary>
    /// Goodreads just showed the shelves of the profile
    /// </summary>
    Accepted = 2,
    /// <summary>
    /// There is no profile number in what was entered
    /// </summary>
    Invalid = 3,
    /// <summary>
    /// There is no such profile, or it is not public
    /// </summary>
    NotPublic = 4,
    /// <summary>
    /// Goodreads could not be read, so nothing is known about the profile
    /// </summary>
    Unreachable = 5
}

/// <param name="UserId">Of the saved profile. 0 when there is none</param>
/// <param name="Status"></param>
public sealed record GoodreadsProfileDto(int UserId, GoodreadsProfileStatus Status);

public sealed record UpdateGoodreadsProfileDto
{
    /// <summary>
    /// The address of the profile or of a shelf, or only its number. An empty one removes the profile
    /// </summary>
    public string Profile { get; set; } = string.Empty;
}
