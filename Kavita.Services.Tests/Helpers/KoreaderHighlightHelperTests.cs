using HtmlAgilityPack;
using Kavita.Models.DTOs.Reader;
using Kavita.Services.Helpers;

namespace Kavita.Services.Tests.Helpers;

public class KoreaderHighlightHelperTests
{
    [Theory]
    // Within a paragraph
    [InlineData("<p>One two three.</p>", "//body/p", "two", "//body/p[1]", "//body/p[1]")]
    // The second of two that are the same
    [InlineData("<p>One two.</p><p>One two.</p>", "//body/p[2]", "One two", "//body/p[2]", "//body/p[2]")]
    // Spaces and line breaks in the file, entities, and formatting
    [InlineData("<p>Spice &amp;\n     <em>Wolf</em>&nbsp;is <b><i>g</i>ood</b></p>", "//body/p", "Spice & Wolf is good", "//body/p[1]", "//body/p[1]")]
    // Over several paragraphs, where KOReader sends a line break
    [InlineData("<div><h1>Title</h1>\n<p>One two.</p>\n<p>Three.</p><p>Four five.</p></div>", "//body/div/p[1]", "two.\nThree.\nFour", "//body/div[1]/p[1]", "//body/div[1]/p[3]")]
    // From one part of the page to another
    [InlineData("<div><p>One.</p><p>Two.</p></div><p>Three.</p><div><section><p>Four.</p><p>Five.</p></section></div>", "//body/div[1]/p[2]", "Two.\nThree.\nFour.", "//body/div[1]", "//body/div[2]")]
    // A line break that is not in the file
    [InlineData("<p>Roses are red,<br/>violets are blue</p>", "//body/p", "red,\nviolets", "//body/p[1]", "//body/p[1]")]
    // The same over several elements, with white space between their paragraphs
    [InlineData("<div>\n<p>One.</p>\n<hr/>\n<p>Two.</p>\n</div>\n<div> <p>Red,<br/>blue</p></div>", "//body/div[1]/p[1]", "One.\nTwo.\nRed,\nblue", "//body/div[1]", "//body/div[2]")]
    // From the text of an element into one inside it
    [InlineData("<blockquote>One two<p>three four</p></blockquote>", "//body/blockquote", "two\nthree", "//body/blockquote[1]", "//body/blockquote[1]")]
    // Soft hyphens, which KOReader leaves out
    [InlineData("<p>An extra\u00ADordi&shy;nary day</p>", "//body/p", "extraordinary", "//body/p[1]", "//body/p[1]")]
    // Text without a paragraph
    [InlineData("One <i>two</i> three", "//body/text()", "two three", "//body", "//body")]
    // The position leads nowhere, to the wrong place, or is no path at all
    [InlineData("<p>One.</p><p>Two.</p>", "//body/table/autoboxing", "Two.", "//body/p[2]", "//body/p[2]")]
    [InlineData("<p>One.</p><p>Two.</p>", "//body/p[2]", "One.", "//body/p[1]", "//body/p[1]")]
    [InlineData("<p>One.</p><p>Two.</p>", "//body/p[", "Two.", "//body/p[2]", "//body/p[2]")]
    [InlineData("<p>One.</p><p>Two.</p>", null, "Two.", "//body/p[2]", "//body/p[2]")]
    public void FindsTheHighlight_WhereTheReaderDrawsIt(string body, string? xPath, string text, string start, string end)
    {
        var location = KoreaderHighlightHelper.Find(Load(body), xPath, text);

        Assert.NotNull(location);
        Assert.Equal(start, location.StartXPath);
        Assert.Equal(end, location.EndXPath);
        Assert.Equal(Letters(text), Letters(location.Text));
        Assert.Equal(Letters(text), Letters(Draw(body, location)));
    }

    [Theory]
    [InlineData("<p>One two.</p>", "three")]
    [InlineData("<p>One two.</p>", " \n")]
    [InlineData("<p>One</p><script>two</script><style>two</style>", "two")]
    public void FindsNothing_WhenTheTextIsNotThere(string body, string text)
    {
        Assert.Null(KoreaderHighlightHelper.Find(Load(body), "//body/p", text));
    }

    [Fact]
    public void KeepsTheTextOfKoreader_WhenTheReaderFindsIt()
    {
        var location = KoreaderHighlightHelper.Find(Load("<p>One.</p><p>Two.</p>"), "//body/p[1]", "One.\nTwo.");

        Assert.Equal("One.\nTwo.", location?.Text);
    }

    private static HtmlDocument Load(string body)
    {
        var doc = new HtmlDocument { OptionFixNestedTags = true };
        doc.LoadHtml($"<html><head><title>two</title></head><body>{body}</body></html>");
        return doc;
    }

    /// <summary>
    /// What the reader highlights, see BookService.InjectAnnotations
    /// </summary>
    private static string Draw(string body, HighlightLocation location)
    {
        var doc = Load(body);
        var annotation = new AnnotationDto
        {
            Id = 1, XPath = location.StartXPath, EndingXPath = location.EndXPath, SelectedText = location.Text,
            ChapterId = 1, VolumeId = 1, SeriesId = 1, LibraryId = 1, OwnerUserId = 1
        };
        if (annotation.XPath == annotation.EndingXPath) AnnotationHelper.InjectSingleElementAnnotations(doc, [annotation]);
        else AnnotationHelper.InjectMultiElementAnnotations(doc, [annotation]);

        return string.Concat(doc.DocumentNode.Descendants("app-epub-highlight").Select(n => HtmlEntity.DeEntitize(n.InnerText)));
    }

    private static string Letters(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c != '\u00AD'));
}
