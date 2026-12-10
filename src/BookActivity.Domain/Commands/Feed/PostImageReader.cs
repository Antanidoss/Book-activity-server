using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Models;
using Microsoft.AspNetCore.Http;

namespace BookActivity.Domain.Commands.Feed;

internal static class PostImageReader
{
    private static readonly SemaphoreSlim CodecSlots = new(2);

    public static async Task<(PostImage Image, PostError Error)> ReadAsync(IFormFile file, bool optimize, CancellationToken ct)
    {
        if (file is not { Length: > 0 and <= CreatePost.MaxImageBytes })
            return (null, PostError.ImageSize);

        await CodecSlots.WaitAsync(ct);
        try
        {
            var data = new byte[checked((int)file.Length)];
            await using var upload = file.OpenReadStream();
            await upload.ReadExactlyAsync(data, ct);
            var png = data.AsSpan().StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]);
            if (!png && !data.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xff, 0xd8, 0xff]))
                return (null, PostError.ImageFormat);

            var directory = Directory.CreateTempSubdirectory("post-image-");
            try
            {
                var input = Path.Combine(directory.FullName, png ? "input.png" : "input.jpg");
                await File.WriteAllBytesAsync(input, data, ct);
                // Split the memory available to this replica between its two decoders and the API.
                var memoryMb = Math.Clamp(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (4 * 1024 * 1024), 1, 2000);
                var validation = png
                    ? await RunAsync("pngcheck", ["-q", input], ct)
                    : await RunAsync("djpeg", ["-strict", "-maxmemory", memoryMb.ToString(CultureInfo.InvariantCulture) + "m",
                        "-scale", "1/8", "-outfile", OperatingSystem.IsWindows() ? "NUL" : "/dev/null", input], ct);
                if (validation != PostError.None)
                    return (null, validation);

                if (optimize && (png || IsSingleJpeg(data)))
                {
                    var output = Path.Combine(directory.FullName, png ? "output.png" : "output.jpg");
                    // Allow room for the optimizer's working buffers as well as the uncompressed PNG.
                    var pngBudget = Math.Clamp(memoryMb / 4, 1, 128).ToString(CultureInfo.InvariantCulture) + "MiB";
                    var optimized = png
                        ? await RunAsync("oxipng", ["-o", "1", "--nx", "--threads", "1", "--max-raw-size", pngBudget,
                            "--out", output, input], ct)
                        : await RunAsync("jpegtran", ["-strict", "-maxmemory", "128m", "-copy", "all", "-optimize",
                            "-outfile", output, input], ct);
                    var result = new FileInfo(output);
                    if (optimized == PostError.None && result.Exists && result.Length > 0 && result.Length < data.Length)
                        data = await File.ReadAllBytesAsync(output, ct);
                }

                return (new PostImage { ContentType = png ? "image/png" : "image/jpeg", Data = data }, PostError.None);
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        }
        finally
        {
            CodecSlots.Release();
        }
    }

    // Skip metadata segments (EXIF can hold a JPEG thumbnail), then preserve any data after the primary image.
    private static bool IsSingleJpeg(ReadOnlySpan<byte> data)
    {
        var offset = 2;
        while (offset + 4 <= data.Length && data[offset] == 0xff)
        {
            var marker = data[offset + 1];
            if (marker == 0xff)
            {
                offset++;
                continue;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(data[(offset + 2)..]);
            if (length < 2 || length > data.Length - offset - 2)
                return false;

            offset += 2 + length;
            if (marker == 0xda)
            {
                var end = data[offset..].IndexOf((ReadOnlySpan<byte>)[0xff, 0xd9]);
                return end >= 0 && offset + end + 2 == data.Length;
            }
        }

        return false;
    }

    private static async Task<PostError> RunAsync(string command, string[] arguments, CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo(command)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            return PostError.ImageProcessing;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode == 0)
                return PostError.None;

            var reason = await stderr;
            return reason.Contains("memory", StringComparison.OrdinalIgnoreCase) ||
                reason.Contains("backing store", StringComparison.OrdinalIgnoreCase)
                ? PostError.ImageProcessing : PostError.DamagedImage;
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill();
            await process.WaitForExitAsync();
            ct.ThrowIfCancellationRequested();
            return PostError.ImageProcessing;
        }
        finally
        {
            await Task.WhenAll(stdout, stderr);
        }
    }
}
