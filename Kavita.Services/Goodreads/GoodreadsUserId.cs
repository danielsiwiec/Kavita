using System.Text.RegularExpressions;

namespace Kavita.Services.Goodreads;

public static partial class GoodreadsUserId
{
    /// <summary>
    /// Reads the number from what people copy from Goodreads: the number, or the address of the profile or of a shelf
    /// </summary>
    /// <returns>Null when there is no user in it</returns>
    public static int? Parse(string? value)
    {
        var match = UserIdRegex().Match(value?.Trim() ?? string.Empty);
        return match.Success && int.TryParse(match.Groups["id"].Value, out var id) && id > 0 ? id : null;
    }

    [GeneratedRegex(@"^(?:(?:https?://)?(?:www\.)?goodreads\.com/(?:user/show|review/list)/)?(?<id>\d+)(?:-|$|[/?#])", RegexOptions.IgnoreCase)]
    private static partial Regex UserIdRegex();
}
