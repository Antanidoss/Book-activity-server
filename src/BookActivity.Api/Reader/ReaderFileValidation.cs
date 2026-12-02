using System.IO.Compression;
using System.Text;

namespace BookActivity.Api.Reader;

public static class ReaderFileValidation
{
    public const int MaxBytes = 50 * 1024 * 1024;
    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(value =>
    {
        uint crc = (uint)value;
        for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xedb88320u : crc >> 1;
        return crc;
    }).ToArray();
    public static bool IsSupported(string name, byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes) return false;
        var extension = Path.GetExtension(name);
        if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return bytes.AsSpan().StartsWith("%PDF-"u8);
        if (!extension.Equals(".epub", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var stream = new MemoryStream(bytes);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            if (zip.Entries.Count > 10000 || zip.Entries.Sum(e => e.Length) > 200L * 1024 * 1024) return false;
            if (zip.Entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != zip.Entries.Count) return false;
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
                    for (int i = 0; i < read; i++) crc = CrcTable[(crc ^ buffer[i]) & 255] ^ (crc >> 8);
                    actual += read;
                    expanded += read;
                    if (actual > entry.Length || expanded > 200L * 1024 * 1024) return false;
                }
                if (actual != entry.Length || ~crc != entry.Crc32) return false;
            }
            var type = zip.GetEntry("mimetype");
            if (type == null || type.Length > 100 || zip.GetEntry("META-INF/container.xml") == null) return false;
            using var reader = new StreamReader(type.Open(), Encoding.UTF8);
            return reader.ReadToEnd() == "application/epub+zip";
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or OverflowException) { return false; }
    }
}
