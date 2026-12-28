namespace Kavita.Models.DTOs.Hardcover;

/// <summary>
/// How a run that reads or changes the shelf on Hardcover went
/// </summary>
public enum HardcoverShelfResult
{
    Success = 0,
    /// <summary>
    /// Hardcover showed no books at all, although it did before, so nothing was changed
    /// </summary>
    EmptyLibrary = 1,
    /// <summary>
    /// Hardcover could not be read or changed. The next run continues from there
    /// </summary>
    Failed = 2,
    /// <summary>
    /// The key works, but may not read or change the shelf
    /// </summary>
    MissingPermission = 3
}
