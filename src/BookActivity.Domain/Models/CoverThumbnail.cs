using SkiaSharp;
using System;
using System.IO;

namespace BookActivity.Domain.Models;

public static class CoverThumbnail
{
    private const int MaxDecodedPixels = 12_000_000;
    private const int MaxPreviewBytes = 4096;

    public static string Preview(byte[] source)
    {
        if (source is not { Length: > 0 })
        {
            return null;
        }

        using var codec = SKCodec.Create(new MemoryStream(source, writable: false));
        if (codec == null)
        {
            return null;
        }

        var data = Encode(codec, 96, 55);
        if (data is { Length: > MaxPreviewBytes })
        {
            data = Encode(codec, 64, 50);
        }

        return data is { Length: <= MaxPreviewBytes } ? Convert.ToBase64String(data) : null;
    }

    internal static byte[] Encode(SKCodec codec, int maxWidth, int quality)
    {
        // Let the browser handle originals that require EXIF rotation or mirroring.
        if (codec.EncodedOrigin != SKEncodedOrigin.TopLeft)
        {
            return null;
        }

        var info = codec.Info;
        var width = Math.Min(info.Width, maxWidth);
        var height = Math.Max(1, (int)Math.Round((double)info.Height * width / info.Width));
        var scale = (float)width / info.Width;
        if (codec.EncodedFormat == SKEncodedImageFormat.Jpeg)
        {
            // JPEG decodes in eighths. Round up so thin lettering never needs upscaling.
            scale = MathF.Ceiling(scale * 8) / 8;
        }

        var size = codec.GetScaledDimensions(scale);
        if (height > 1200 || (long)size.Width * size.Height > MaxDecodedPixels)
        {
            return null;
        }

        using var decoded = new SKBitmap(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        if (codec.GetPixels(decoded.Info, decoded.GetPixels()) != SKCodecResult.Success)
        {
            return null;
        }

        var target = new SKSizeI(width, height);
        using var scaled = size == target
            ? null
            : decoded.Resize(target, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var thumbnail = size == target ? decoded : scaled;
        using var data = thumbnail?.Encode(SKEncodedImageFormat.Webp, quality);

        return data?.ToArray();
    }
}
