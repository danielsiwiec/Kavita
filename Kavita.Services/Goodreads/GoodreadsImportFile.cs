using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Kavita.Models.DTOs.Goodreads;

namespace Kavita.Services.Goodreads;

/// <summary>
/// A file for the import page of Goodreads, with the columns and dates of the one its export creates
/// </summary>
public static class GoodreadsImportFile
{
    public const string Name = "goodreads-import.csv";
    private const string DateFormat = "yyyy/MM/dd";
    private static readonly string[] Columns = ["Title", "Author", "ISBN", "ISBN13", "Date Read", "Date Added", "Bookshelves", "Exclusive Shelf"];

    /// <param name="changes">Those without an ISBN are left out, as Goodreads would, and so are removals, which it can't import</param>
    /// <param name="today"></param>
    public static string Create(IEnumerable<GoodreadsChangeDto> changes, DateOnly today)
    {
        var rows = changes
            .Where(c => c is { Isbn: not null, Kind: not GoodreadsChangeKind.Remove })
            .Select(c =>
            {
                var shelf = GetShelf(c.Kind);
                return new[] { c.Title, c.Author ?? string.Empty, c.Isbn!.Length == 10 ? c.Isbn : string.Empty, c.Isbn.Length == 13 ? c.Isbn : string.Empty, Format(c.FinishedOn), Format(today), shelf, shelf };
            });

        return string.Concat(rows.Prepend(Columns).Select(row => string.Join(',', row.Select(Quote)) + "\r\n"));
    }

    private static string GetShelf(GoodreadsChangeKind kind) => kind switch
    {
        GoodreadsChangeKind.Read => "read",
        GoodreadsChangeKind.CurrentlyReading => "currently-reading",
        _ => "to-read"
    };

    private static string Format(DateOnly? date) => date?.ToString(DateFormat, CultureInfo.InvariantCulture) ?? string.Empty;

    private static string Quote(string value) => value.IndexOfAny([',', '"', '\r', '\n']) < 0 ? value : $"\"{value.Replace("\"", "\"\"")}\"";
}
