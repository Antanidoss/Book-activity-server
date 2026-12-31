using BookActivity.Infrastructure.Data.Reader;
using System.IO.Compression;
using System.Text;

namespace BookActivity.Domain.Test;

public class ReaderFileValidationTests
{
    [Test]
    public void Fb2AcceptsRussianTextInWindows1251()
    {
        const string book = """
            <?xml version="1.0" encoding="windows-1251"?>
            <FictionBook xmlns="http://www.gribuser.ru/xml/fictionbook/2.0">
              <body><section><p>Глава первая</p></section></body>
            </FictionBook>
            """;
        var bytes = CodePagesEncodingProvider.Instance.GetEncoding(1251)!.GetBytes(book);
        Assert.That(ReaderFileValidation.IsSupported("book.FB2", bytes), Is.True);
        Assert.That(ReaderFileValidation.IsSupported("book.epub", bytes), Is.False);
        Assert.That(ReaderFileValidation.IsSupported("book.fb2.zip", bytes), Is.False);
    }

    [TestCase("%PDF-1.7")]
    [TestCase("<html><body><section><p>Text</p></section></body></html>")]
    [TestCase("<FictionBook><description>Metadata only</description></FictionBook>")]
    [TestCase("<FictionBook><body><section><p> </p></section></body></FictionBook>")]
    [TestCase("<FictionBook><body><section><p>Text</p></section></body>")]
    [TestCase("<!DOCTYPE FictionBook><FictionBook><body><section><p>Text</p></section></body></FictionBook>")]
    public void Fb2RejectsInvalidUnsafeOrEmptyBooks(string content)
    {
        Assert.That(ReaderFileValidation.IsSupported("book.fb2", Encoding.UTF8.GetBytes(content)), Is.False);
    }

    [Test, Category("ImportReaderAudit")]
    public void EpubResolvesChaptersRelativeToAPackageInADirectoryContainingAHash()
    {
        byte[] BookIn(string directory)
        {
            using var output = new MemoryStream();
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
            {
                void Add(string path, string text)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(path, CompressionLevel.NoCompression).Open(), new UTF8Encoding(false));
                    writer.Write(text);
                }

                Add("mimetype", "application/epub+zip");
                Add("META-INF/container.xml", $"""
                    <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
                      <rootfiles><rootfile full-path="{Uri.EscapeDataString(directory)}/book.opf" media-type="application/oebps-package+xml"/></rootfiles>
                    </container>
                    """);
                Add($"{directory}/book.opf", """
                    <package version="3.0" unique-identifier="id" xmlns="http://www.idpf.org/2007/opf">
                      <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                        <dc:identifier id="id">urn:example:volume</dc:identifier><dc:title>Volume two</dc:title>
                        <dc:language>en</dc:language><meta property="dcterms:modified">2026-01-01T00:00:00Z</meta>
                      </metadata>
                      <manifest><item id="chapter" properties="nav" href="chapter.xhtml" media-type="application/xhtml+xml"/></manifest>
                      <spine><itemref idref="chapter"/></spine>
                    </package>
                    """);
                Add($"{directory}/chapter.xhtml", """
                    <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
                      <head><title>Volume two</title></head>
                      <body><nav epub:type="toc"><ol><li><a href="#chapter">Chapter</a></li></ol></nav><p id="chapter">Text.</p></body>
                    </html>
                    """);
            }

            return output.ToArray();
        }

        Assert.That(ReaderFileValidation.IsSupported("book.epub", BookIn("Volume2")), Is.True);
        Assert.That(ReaderFileValidation.IsSupported("book.epub", BookIn("Volume#2")), Is.True);
    }

    [Test]
    public void PdfRequiresPdfHeaderAndMatchingExtension()
    {
        Assert.That(ReaderFileValidation.IsSupported("book.pdf", Encoding.ASCII.GetBytes("%PDF-1.7\n")), Is.True);
        Assert.That(ReaderFileValidation.IsSupported("book.epub", Encoding.ASCII.GetBytes("%PDF-1.7\n")), Is.False);
        Assert.That(ReaderFileValidation.IsSupported("book.pdf", Encoding.ASCII.GetBytes("not a pdf")), Is.False);
    }

    [Test]
    public void EpubRequiresMimetypeAndContainer()
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("mimetype").Open()))
                writer.Write("application/epub+zip");
            using (var writer = new StreamWriter(zip.CreateEntry("META-INF/container.xml").Open()))
                writer.Write("<container><rootfiles><rootfile full-path=\"book.opf\"/></rootfiles></container>");
            using (var writer = new StreamWriter(zip.CreateEntry("book.opf").Open()))
                writer.Write("<package><metadata/><manifest><item id=\"chapter\" href=\"chapter.xhtml\"/></manifest><spine><itemref idref=\"chapter\"/></spine></package>");
            using (var writer = new StreamWriter(zip.CreateEntry("chapter.xhtml").Open()))
                writer.Write("<html xmlns=\"http://www.w3.org/1999/xhtml\"><head/><body>text</body></html>");
        }

        Assert.That(ReaderFileValidation.IsSupported("book.epub", output.ToArray()), Is.True);
        Assert.That(ReaderFileValidation.IsSupported("book.epub", new byte[] { 1, 2, 3 }), Is.False);
    }

    [Test]
    public void EpubRejectsMissingOrMalformedPackage()
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("mimetype").Open()))
                writer.Write("application/epub+zip");
            using (var writer = new StreamWriter(zip.CreateEntry("META-INF/container.xml").Open()))
                writer.Write("<container/>");
        }

        Assert.That(ReaderFileValidation.IsSupported("book.epub", output.ToArray()), Is.False);
    }

    [TestCase("missing.xhtml")]
    [TestCase("https://example.invalid/chapter.xhtml")]
    public void EpubRejectsSpineWithMissingOrExternalChapter(string href)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("mimetype").Open()))
                writer.Write("application/epub+zip");
            using (var writer = new StreamWriter(zip.CreateEntry("META-INF/container.xml").Open()))
                writer.Write("<container><rootfile full-path=\"book.opf\"/></container>");
            using (var writer = new StreamWriter(zip.CreateEntry("book.opf").Open()))
                writer.Write($"<package><metadata/><manifest><item id=\"x\" href=\"{href}\"/></manifest><spine><itemref idref=\"x\"/></spine></package>");
        }

        Assert.That(ReaderFileValidation.IsSupported("book.epub", output.ToArray()), Is.False);
    }

    [Test]
    public void EpubRejectsEmptySpineChapter()
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("mimetype").Open()))
                writer.Write("application/epub+zip");
            using (var writer = new StreamWriter(zip.CreateEntry("META-INF/container.xml").Open()))
                writer.Write("<container><rootfile full-path=\"book.opf\"/></container>");
            using (var writer = new StreamWriter(zip.CreateEntry("book.opf").Open()))
                writer.Write("<package><metadata/><manifest><item id=\"x\" href=\"chapter.xhtml\"/></manifest><spine><itemref idref=\"x\"/></spine></package>");
            zip.CreateEntry("chapter.xhtml");
        }

        Assert.That(ReaderFileValidation.IsSupported("book.epub", output.ToArray()), Is.False);
    }

    [TestCase(false, false)]
    [TestCase(true, true)]
    public void EpubRequiresMetadataAndUniqueManifestIds(bool metadata, bool duplicate)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("mimetype").Open()))
                writer.Write("application/epub+zip");
            using (var writer = new StreamWriter(zip.CreateEntry("META-INF/container.xml").Open()))
                writer.Write("<container><rootfile full-path=\"book.opf\"/></container>");
            using (var writer = new StreamWriter(zip.CreateEntry("book.opf").Open()))
                writer.Write($"<package>{(metadata ? "<metadata/>" : "")}<manifest><item id=\"x\" href=\"chapter.xhtml\"/>{(duplicate ? "<item id=\"x\" href=\"missing.xhtml\"/>" : "")}</manifest><spine><itemref idref=\"x\"/></spine></package>");
            using (var writer = new StreamWriter(zip.CreateEntry("chapter.xhtml").Open()))
                writer.Write("<html><head/><body>text</body></html>");
        }

        Assert.That(ReaderFileValidation.IsSupported("book.epub", output.ToArray()), Is.False);
    }

    [Test]
    public void EpubRejectsAnEntryWhoseDeclaredLengthDoesNotMatchDecompressedContent()
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("mimetype").Open()))
                writer.Write("application/epub+zip");
            using (var writer = new StreamWriter(zip.CreateEntry("META-INF/container.xml").Open()))
                writer.Write("<container/>");
            using (var writer = new StreamWriter(zip.CreateEntry("chapter.xhtml").Open()))
                writer.Write(new string('a', 10000));
        }

        var bytes = output.ToArray();
        var chapterName = Encoding.UTF8.GetBytes("chapter.xhtml");
        bool changed = false;
        for (int i = 0; i < bytes.Length - 46; i++)
        {
            if (BitConverter.ToUInt32(bytes, i) == 0x02014b50 && bytes.AsSpan(i + 46, chapterName.Length).SequenceEqual(chapterName))
            {
                BitConverter.GetBytes(1).CopyTo(bytes, i + 24);
                changed = true;
                break;
            }
        }

        Assert.That(changed, Is.True);
        Assert.That(ReaderFileValidation.IsSupported("book.epub", bytes), Is.False);
    }
}
