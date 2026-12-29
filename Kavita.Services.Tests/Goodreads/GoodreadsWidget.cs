using System.Net;
using System.Text;

namespace Kavita.Services.Tests.Goodreads;

/// <summary>
/// Answers with the script Goodreads serves for a shelf widget
/// </summary>
internal static class GoodreadsWidget
{
    private const string WidgetId = "179842784301";

    internal sealed record ShelvedBook(string Title, string Author, int? BookId, long ReviewId = 8_123_456_789);

    public static string Script(IEnumerable<ShelvedBook> books, string shelf = "to-read")
    {
        var html = new StringBuilder();
        html.Append($"  <div class=\"gr_custom_container_{WidgetId}\">\n    <h2 class=\"gr_custom_header_{WidgetId}\">\n");
        html.Append($"    <a rel=\"nofollow\" href=\"https://www.goodreads.com/review/list/1-reader?shelf={shelf}&amp;utm_medium=api\">reader</a>\n    </h2>\n");

        foreach (var book in books)
        {
            var cover = book.BookId == null
                ? "https://s.gr-assets.com/assets/nophoto/book/50x75-a91bf249278a81aabab721ef782c4a74.png"
                : $"https://i.gr-assets.com/images/S/compressed.photo.goodreads.com/books/1663709589l/{book.BookId}._SY75_.jpg";
            var link = $"https://www.goodreads.com/review/show/{book.ReviewId}?utm_medium=api&amp;utm_source=custom_widget";

            html.Append($"      <div class=\"gr_custom_each_container_{WidgetId}\">\n");
            html.Append($"          <div class=\"gr_custom_book_container_{WidgetId}\">\n            <a rel=\"nofollow\" href=\"{link}\"><img border=\"0\" src=\"{cover}\" /></a>\n          </div>\n");
            html.Append($"          <div class=\"gr_custom_title_{WidgetId}\">\n            <a rel=\"nofollow\" href=\"{link}\">{WebUtility.HtmlEncode(book.Title)}</a>\n          </div>\n");
            html.Append($"          <div class=\"gr_custom_author_{WidgetId}\">\n            by <a rel=\"nofollow\" href=\"https://www.goodreads.com/author/show/1\">{WebUtility.HtmlEncode(book.Author)}</a>\n          </div>\n");
            html.Append("      </div>\n");
        }

        html.Append("  </div>\n");

        return ToScript(html.ToString());
    }

    /// <summary>
    /// What Goodreads answers for a profile that does not exist or is not public
    /// </summary>
    public static string NoShelf => ToScript("  This <a rel=\"nofollow\" href=\"https://www.goodreads.com/\">Goodreads</a>\n  widget is not correct.\n");

    private static string ToScript(string html)
    {
        var escaped = html.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("'", "\\'").Replace("</", "<\\/").Replace("\n", "\\n");
        return $"  var widget_code = '{escaped}'\n  var widget_div = document.getElementById('gr_custom_widget_{WidgetId}')\n";
    }
}
