using System.IO.Abstractions;
using System.IO.Compression;
using Kavita.API.Database;
using Kavita.API.Services;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace Kavita.Services.Tests.Hardcover;

public sealed class GoodreadsIdentifierTests : IDisposable
{
    private readonly string _epub = Path.Join(Path.GetTempPath(), $"{Guid.NewGuid():N}.epub");
    private readonly BookService _bookService = new(Substitute.For<ILogger<BookService>>(),
        new DirectoryService(Substitute.For<ILogger<DirectoryService>>(), new FileSystem()),
        Substitute.For<IMediaErrorService>(), Substitute.For<IUnitOfWork>());

    public void Dispose() => File.Delete(_epub);

    [Theory]
    [InlineData("<dc:identifier opf:scheme=\"GOODREADS\">76680</dc:identifier>", "https://www.goodreads.com/book/show/76680")]
    [InlineData("<dc:identifier>goodreads:76680</dc:identifier>", "https://www.goodreads.com/book/show/76680")]
    [InlineData("<dc:identifier opf:scheme=\"GOODREADS\">not-a-number</dc:identifier>", "")]
    [InlineData("<dc:identifier opf:scheme=\"AMAZON\">76680</dc:identifier>", "")]
    [InlineData("<dc:identifier opf:scheme=\"URL\">https://example.com/a</dc:identifier><dc:identifier opf:scheme=\"GOODREADS\">76680</dc:identifier>",
        "https://example.com/a,https://www.goodreads.com/book/show/76680")]
    public void GoodreadsId_BecomesAWebLink(string identifiers, string expectedWebLinks)
    {
        WriteEpub(identifiers);

        var comicInfo = _bookService.GetComicInfo(_epub, out _);

        Assert.NotNull(comicInfo);
        Assert.Equal(expectedWebLinks, comicInfo.Web ?? string.Empty);
    }

    private void WriteEpub(string identifiers)
    {
        using var archive = ZipFile.Open(_epub, ZipArchiveMode.Create);
        Write(archive, "mimetype", "application/epub+zip");
        Write(archive, "META-INF/container.xml",
            """
            <?xml version="1.0"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles><rootfile full-path="content.opf" media-type="application/oebps-package+xml"/></rootfiles>
            </container>
            """);
        Write(archive, "content.opf",
            $"""
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="2.0" unique-identifier="uid">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:opf="http://www.idpf.org/2007/opf">
                <dc:title>A Book</dc:title><dc:language>en</dc:language>
                <dc:identifier id="uid" opf:scheme="uuid">0c5b2c1e-1111-4222-8333-444455556666</dc:identifier>
                {identifiers}
              </metadata>
              <manifest>
                <item id="page" href="page.xhtml" media-type="application/xhtml+xml"/>
                <item id="ncx" href="toc.ncx" media-type="application/x-dtbncx+xml"/>
              </manifest>
              <spine toc="ncx"><itemref idref="page"/></spine>
            </package>
            """);
        Write(archive, "page.xhtml", "<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title>A Book</title></head><body><p>Hello</p></body></html>");
        Write(archive, "toc.ncx",
            """
            <?xml version="1.0" encoding="utf-8"?>
            <ncx xmlns="http://www.daisy.org/z3986/2005/ncx/" version="2005-1">
              <head/><docTitle><text>A Book</text></docTitle>
              <navMap><navPoint id="p1" playOrder="1"><navLabel><text>Page</text></navLabel><content src="page.xhtml"/></navPoint></navMap>
            </ncx>
            """);
    }

    private static void Write(ZipArchive archive, string name, string content)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(content);
    }
}
