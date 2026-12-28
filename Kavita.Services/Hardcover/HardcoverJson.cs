using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Kavita.Services.Hardcover;

/// <summary>
/// Reads answers in which any value may be missing or null
/// </summary>
internal static class HardcoverJson
{
    public static bool TryGet(this JsonElement element, string name, out JsonElement value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Null;
    }

    public static string GetText(this JsonElement element, string name) => element.TryGet(name, out var value) ? value.ToString() : string.Empty;

    /// <remarks>The search writes numbers as text</remarks>
    public static int GetNumber(this JsonElement element, string name) => (int) element.GetDecimal(name);

    public static decimal GetDecimal(this JsonElement element, string name)
    {
        return decimal.TryParse(element.GetText(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;
    }

    public static bool IsTrue(this JsonElement element, string name) => element.TryGet(name, out var value) && value.ValueKind == JsonValueKind.True;

    public static IEnumerable<JsonElement> GetList(this JsonElement element, string name)
    {
        return element.TryGet(name, out var values) && values.ValueKind == JsonValueKind.Array ? values.EnumerateArray() : Enumerable.Empty<JsonElement>();
    }
}
