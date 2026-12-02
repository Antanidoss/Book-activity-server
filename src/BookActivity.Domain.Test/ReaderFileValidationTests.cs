using BookActivity.Api.Reader;
using System.IO.Compression;
using System.Text;

namespace BookActivity.Domain.Test;

public class ReaderFileValidationTests
{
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
            using (var writer = new StreamWriter(zip.CreateEntry("mimetype").Open())) writer.Write("application/epub+zip");
            using (var writer = new StreamWriter(zip.CreateEntry("META-INF/container.xml").Open())) writer.Write("<container/>");
        }
        Assert.That(ReaderFileValidation.IsSupported("book.epub", output.ToArray()), Is.True);
        Assert.That(ReaderFileValidation.IsSupported("book.epub", new byte[] { 1, 2, 3 }), Is.False);
    }

    [Test]
    public void EpubRejectsAnEntryWhoseDeclaredLengthDoesNotMatchDecompressedContent()
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("mimetype").Open())) writer.Write("application/epub+zip");
            using (var writer = new StreamWriter(zip.CreateEntry("META-INF/container.xml").Open())) writer.Write("<container/>");
            using (var writer = new StreamWriter(zip.CreateEntry("chapter.xhtml").Open())) writer.Write(new string('a', 10000));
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
