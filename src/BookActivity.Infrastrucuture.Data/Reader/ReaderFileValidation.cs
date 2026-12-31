using System;
using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace BookActivity.Infrastructure.Data.Reader;

public static class ReaderFileValidation
{
    public const int MaxBytes = 50 * 1024 * 1024;
    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(value =>
    {
        uint crc = (uint)value;
        for (int bit = 0; bit < 8; bit++)
            crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xedb88320u : crc >> 1;
        return crc;
    }).ToArray();
    public static bool IsSupported(string name, byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes)
            return false;
        var extension = Path.GetExtension(name);
        if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return bytes.AsSpan().StartsWith("%PDF-"u8);
        try
        {
            using var stream = new MemoryStream(bytes);
            if (extension.Equals(".fb2", StringComparison.OrdinalIgnoreCase))
            {
                return IsFictionBook(stream);
            }

            if (!extension.Equals(".epub", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            if (zip.Entries.Count > 10000 || zip.Entries.Sum(e => e.Length) > 200L * 1024 * 1024)
                return false;
            if (zip.Entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count()
                != zip.Entries.Count)
                return false;
            long expanded = 0;
            var buffer = new byte[65536];
            foreach (var entry in zip.Entries)
            {
                using var content = entry.Open();
                long actual = 0;
                uint crc = uint.MaxValue;
                int read;
                while ((read = content.Read(buffer, 0, buffer.Length)) > 0)
                {
                    for (int i = 0; i < read; i++)
                        crc = CrcTable[(crc ^ buffer[i]) & 255] ^ (crc >> 8);
                    actual += read;
                    expanded += read;
                    if (actual > entry.Length || expanded > 200L * 1024 * 1024)
                        return false;
                }

                if (actual != entry.Length || ~crc != entry.Crc32)
                    return false;
            }

            var type = zip.GetEntry("mimetype");
            if (type == null || type.Length > 100 || zip.GetEntry("META-INF/container.xml") == null)
                return false;
            using var reader = new StreamReader(type.Open(), Encoding.UTF8);
            if (reader.ReadToEnd() != "application/epub+zip")
                return false;
            XDocument ReadXml(ZipArchiveEntry entry)
            {
                if (entry.Length > 10 * 1024 * 1024)
                    throw new InvalidDataException();
                using var xml = XmlReader.Create(entry.Open(), new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = 10 * 1024 * 1024
                });
                return XDocument.Load(xml);
            }

            var container = ReadXml(zip.GetEntry("META-INF/container.xml")!);
            var packagePath = container.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile")
                ?.Attribute("full-path")?.Value;
            if (string.IsNullOrWhiteSpace(packagePath))
                return false;
            var packageEntry = zip.GetEntry(packagePath) ?? zip.GetEntry(Uri.UnescapeDataString(packagePath));
            if (packageEntry == null)
                return false;
            var package = ReadXml(packageEntry);
            var metadata = package.Descendants().FirstOrDefault(e => e.Name.LocalName == "metadata");
            var manifest = package.Descendants().FirstOrDefault(e => e.Name.LocalName == "manifest");
            var spine = package.Descendants().FirstOrDefault(e => e.Name.LocalName == "spine");
            if (metadata == null || manifest == null || spine == null)
                return false;
            var entries = manifest.Elements()
                .Where(e => e.Name.LocalName == "item" && e.Attribute("id") != null && e.Attribute("href") != null)
                .GroupBy(e => e.Attribute("id")!.Value).ToArray();
            if (entries.Any(group => group.Count() != 1))
                return false;
            var items = entries.ToDictionary(g => g.Key, g => g.First().Attribute("href")!.Value);
            var references = spine.Elements().Where(e => e.Name.LocalName == "itemref").ToArray();
            if (references.Length == 0)
                return false;
            var packagePathForUri = string.Join("/", packageEntry.FullName.Split('/').Select(Uri.EscapeDataString));
            var packageUri = new Uri("https://epub.invalid/" + packagePathForUri);
            foreach (var reference in references)
            {
                var id = reference.Attribute("idref")?.Value;
                if (id == null || !items.TryGetValue(id, out var href) || string.IsNullOrWhiteSpace(href) ||
                    href.Contains('\\') || href.StartsWith('/') || Uri.TryCreate(href, UriKind.Absolute, out _))
                    return false;
                var target = new Uri(packageUri, href);
                var chapter = zip.GetEntry(Uri.UnescapeDataString(target.AbsolutePath).TrimStart('/'));
                if (target.Host != "epub.invalid"
                    || chapter == null || chapter.Length == 0
                    || chapter.FullName.EndsWith('/'))
                    return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or OverflowException or XmlException or
            UriFormatException)
        {
            return false;
        }
    }

    private static bool IsFictionBook(Stream stream)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var xml = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxBytes
        });
        if (xml.MoveToContent() != XmlNodeType.Element || xml.LocalName != "FictionBook"
            || xml.NamespaceURI is not ("" or "http://www.gribuser.ru/xml/fictionbook/2.0"))
        {
            return false;
        }

        var ns = xml.NamespaceURI;
        var inBody = false;
        var inSection = false;
        var hasText = false;
        var elements = 0;
        while (xml.Read())
        {
            if (xml.NodeType == XmlNodeType.Element)
            {
                if (xml.Depth > 64 || ++elements > 500_000)
                {
                    return false;
                }

                if (xml.Depth == 1)
                {
                    inBody = xml.LocalName == "body" && xml.NamespaceURI == ns;
                }

                if (xml.Depth == 2)
                {
                    inSection = inBody && xml.LocalName == "section" && xml.NamespaceURI == ns;
                }
            }
            else if (inSection && xml.Depth > 2 && xml.NodeType is XmlNodeType.Text or XmlNodeType.CDATA
                && !string.IsNullOrWhiteSpace(xml.Value))
            {
                hasText = true;
            }
        }

        return hasText;
    }
}
