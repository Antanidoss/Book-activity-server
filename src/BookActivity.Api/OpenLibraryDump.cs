using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using System.Text;
using System.Text.Json;
using BookActivity.Initialization;

namespace BookActivity.Api;

internal sealed class OpenLibraryDump(FileStream file)
{
    private const string EditionType = "/type/edition";
    private readonly Dictionary<string, OpenLibraryEdition> editions = [];
    private readonly Dictionary<string, OpenLibraryWork> works = [];
    private readonly Dictionary<string, string> names = [];

    public int Count => editions.Count;

    public int EditionsScanned
    {
        get; private set;
    }

    public void Read(CancellationToken ct)
    {
        ReadRows(EditionType, null, (_, row) =>
        {
            if (OpenLibraryEdition.Read(row) is { } edition)
            {
                editions.TryAdd(edition.WorkKey, edition);
            }
        }, ct);

        if (editions.Count == 0)
        {
            throw new InvalidDataException("No Russian editions found in the Open Library dump.");
        }

        ReadRows("/type/work", editions.ContainsKey, (key, row) =>
        {
            if (OpenLibraryWork.Read(row) is { } work && works.TryAdd(key, work))
            {
                foreach (var author in work.AuthorKeys)
                {
                    names.TryAdd(author, null);
                }
            }
        }, ct);

        ReadRows("/type/author", names.ContainsKey, (key, row) => names[key] = row.Text("name"), ct);
    }

    public IEnumerable<OpenLibraryBook> Books() =>
        editions.Values.Select(e => e.ToBook(works.GetValueOrDefault(e.WorkKey), names)).Where(b => b != null);

    private void ReadRows(string type, Func<string, bool> needed, Action<string, JsonElement> consume,
        CancellationToken ct)
    {
        Console.WriteLine($"Reading Open Library {type} records...");
        var prefix = Encoding.UTF8.GetBytes(type + "\t");
        var firstPass = type == EditionType;
        Span<Range> fields = stackalloc Range[5];
        long number = 0;
        foreach (var line in Lines(firstPass, ct))
        {
            number++;
            var matchesType = line.Span.StartsWith(prefix);
            if (!firstPass && !matchesType)
            {
                continue;
            }

            var count = 0;
            foreach (var field in line.Span.Split((byte)'\t'))
            {
                if (line.Span[field].IsEmpty || count == fields.Length)
                {
                    throw new InvalidDataException($"Invalid dump columns at row {number}.");
                }

                fields[count++] = field;
            }

            if (count != fields.Length || !line.Span.StartsWith("/type/"u8))
            {
                throw new InvalidDataException($"Incomplete dump row {number}.");
            }

            var json = line[fields[4]];
            if (firstPass)
            {
                ValidateJson(json.Span, number);
            }

            if (!matchesType)
            {
                continue;
            }

            if (firstPass)
            {
                EditionsScanned++;
                // Escaped r, u and s all start with \u007. The parser verifies the exact language key.
                if (json.Span.IndexOf("rus"u8) < 0 && json.Span.IndexOf("\\u007"u8) < 0)
                {
                    continue;
                }
            }

            var key = Encoding.UTF8.GetString(line.Span[fields[1]]);
            if (needed != null && !needed(key))
            {
                continue;
            }

            using var document = JsonDocument.Parse(json);
            if (document.RootElement.Text("key") != key)
            {
                throw new InvalidDataException($"Open Library key mismatch at row {number}.");
            }

            consume(key, document.RootElement);
        }
    }

    private static void ValidateJson(ReadOnlySpan<byte> data, long number)
    {
        try
        {
            var reader = new Utf8JsonReader(data);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject || !reader.TrySkip() || reader.Read())
            {
                throw new InvalidDataException($"Invalid JSON object at dump row {number}.");
            }
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"Invalid JSON at dump row {number}.", error);
        }
    }

    // The returned memory is reused on the next read. Keep only the parsed fields.
    private IEnumerable<ReadOnlyMemory<byte>> Lines(bool validate, CancellationToken ct)
    {
        file.Position = 0;
        using var gzip = new GZipStream(file, CompressionMode.Decompress, leaveOpen: true);
        var crc = validate ? new Crc32() : null;
        var buffer = new byte[128 * 1024];
        var pending = 0;
        long size = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var read = gzip.ReadAtLeast(buffer.AsSpan(pending), buffer.Length - pending, throwOnEndOfStream: false);
            if (read == 0)
            {
                break;
            }

            size += read;
            crc?.Append(buffer.AsSpan(pending, read));
            var start = 0;
            var end = pending + read;
            var index = Array.IndexOf(buffer, (byte)'\n', pending, read);
            while (index >= 0)
            {
                yield return buffer.AsMemory(start, index - start);
                start = index + 1;
                index = Array.IndexOf(buffer, (byte)'\n', start, end - start);
            }

            pending = end - start;
            buffer.AsSpan(start, pending).CopyTo(buffer);
            if (pending == buffer.Length)
            {
                Array.Resize(ref buffer, checked(buffer.Length * 2));
            }
        }

        if (pending > 0)
        {
            yield return buffer.AsMemory(0, pending);
        }

        // GZipStream can return EOF even when the final checksum or size is truncated.
        if (validate)
        {
            file.Seek(-8, SeekOrigin.End);
            var trailer = new byte[8];
            file.ReadExactly(trailer);
            if (BinaryPrimitives.ReadUInt32LittleEndian(trailer) != crc.GetCurrentHashAsUInt32() ||
                BinaryPrimitives.ReadUInt32LittleEndian(trailer.AsSpan(4)) != (uint)size)
            {
                throw new InvalidDataException("Invalid or incomplete Open Library gzip trailer.");
            }
        }
    }
}
