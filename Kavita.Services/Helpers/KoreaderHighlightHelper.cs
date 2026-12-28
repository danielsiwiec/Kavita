using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.XPath;
using HtmlAgilityPack;

namespace Kavita.Services.Helpers;

/// <summary>
/// Where Kavita's reader finds a highlight. It looks for the text within the elements from start to end
/// </summary>
public sealed record HighlightLocation(string StartXPath, string EndXPath, string Text);

/// <summary>
/// Finds highlights made in KOReader in the book as Kavita reads it
/// </summary>
public static class KoreaderHighlightHelper
{
    public const string Body = "//body";
    /// <summary>
    /// Invisible characters, which KOReader leaves out: soft hyphen, zero width space, (non-)joiner, word joiner, BOM
    /// </summary>
    private const string Invisible = "\u00AD\u200B\u200C\u200D\u2060\uFEFF";

    /// <summary>
    /// The position only says where to start looking. KOReader reads HTML a little differently, so its path can be off,
    /// and spaces are where it breaks lines. So the letters have to match, and nothing else.
    /// </summary>
    public static HighlightLocation? Find(HtmlDocument doc, string? xPath, string text)
    {
        var letters = Letters(text);
        var body = doc.DocumentNode.SelectSingleNode(Body);
        if (letters.Length == 0 || body == null) return null;

        var nodes = GetTextNodes(body, out var bodyLetters);
        var element = GetElement(doc, xPath);
        var from = nodes.FirstOrDefault(n => element != null && n.Node.AncestorsAndSelf().Contains(element))?.Start ?? 0;

        var start = bodyLetters.IndexOf(letters, from, StringComparison.Ordinal);
        if (start < 0) start = bodyLetters.IndexOf(letters, StringComparison.Ordinal);
        if (start < 0) return null;

        var end = start + letters.Length;
        // Starts and ends with letters, but has the white space in between
        var selected = nodes.Where(n => n.Start < end && n.Start + n.Length > start).ToList();
        var (first, last) = GetSiblings(GetBlock(selected[0].Node), GetBlock(selected[^1].Node));
        var startXPath = GetXPath(first, body);
        var endXPath = GetXPath(last, body);

        // Kavita's reader needs the spaces to match as well
        return new[] {text, GetText(selected, start, end, first.ParentNode)}
            .Where(t => AnnotationHelper.TryResolveAnchors(doc, startXPath, endXPath, t, out _, out _))
            .Select(t => new HighlightLocation(startXPath, endXPath, t))
            .FirstOrDefault();
    }

    private static List<TextNode> GetTextNodes(HtmlNode body, out string letters)
    {
        var nodes = new List<TextNode>();
        var builder = new StringBuilder();
        foreach (var node in body.Descendants().Where(n => n.NodeType == HtmlNodeType.Text && n.ParentNode.Name is not ("script" or "style")))
        {
            var text = HtmlEntity.DeEntitize(node.InnerText);
            var start = builder.Length;
            builder.Append(Letters(text));
            nodes.Add(new TextNode(node, text, start, builder.Length - start));
        }

        letters = builder.ToString();
        return nodes;
    }

    private static string Letters(string text) => string.Concat(text.Where(IsLetter));

    private static bool IsLetter(char c) => !char.IsWhiteSpace(c) && !Invisible.Contains(c);

    private static HtmlNode? GetElement(HtmlDocument doc, string? xPath)
    {
        if (string.IsNullOrEmpty(xPath)) return null;

        try
        {
            return doc.DocumentNode.SelectSingleNode(xPath.ToLowerInvariant());
        }
        catch (XPathException)
        {
            return null;
        }
    }

    private static HtmlNode GetBlock(HtmlNode node)
    {
        return node.Ancestors().First(n => !AnnotationHelper.InlineTags.Contains(n.Name));
    }

    /// <summary>
    /// The reader only goes from one sibling to the next, so these are the elements below the closest common parent
    /// </summary>
    private static (HtmlNode First, HtmlNode Last) GetSiblings(HtmlNode start, HtmlNode end)
    {
        var parents = end.AncestorsAndSelf().ToList();
        var common = start.AncestorsAndSelf().First(parents.Contains);
        if (common == start || common == end) return (common, common);

        return (start.AncestorsAndSelf().First(n => n.ParentNode == common), parents.First(n => n.ParentNode == common));
    }

    private static string GetXPath(HtmlNode node, HtmlNode body) => Body + node.XPath[body.XPath.Length..];

    /// <summary>
    /// The text as it is in the book, with a space between the elements like in the reader
    /// </summary>
    private static string GetText(List<TextNode> nodes, int start, int end, HtmlNode parent)
    {
        var builder = new StringBuilder();
        HtmlNode? previous = null;
        foreach (var node in nodes)
        {
            var element = node.Node.Ancestors().FirstOrDefault(n => n.ParentNode == parent);
            if (previous != null && element != previous) builder.Append(' ');
            previous = element;

            var position = node.Start;
            foreach (var c in node.Text)
            {
                var isLetter = IsLetter(c);
                if (position >= start && position < end) builder.Append(c);
                if (isLetter) position++;
            }
        }

        return string.Join(' ', builder.ToString().Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));
    }

    private sealed record TextNode(HtmlNode Node, string Text, int Start, int Length);
}
