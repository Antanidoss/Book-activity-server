using System;
using BookActivity.Shared.Models;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using SkiaSharp;

namespace BookActivity.Domain.Commands.AppUserCommands;

internal static class AvatarThumbnail
{
    private const int Size = 256;
    private const int MaxSide = 2048;
    internal const int MaxStoredBytes = 300 * 1024;

    public static ValidationResult InvalidImage() => new([
        new ValidationFailure(nameof(AppUserCommand.AvatarImage), "Invalid avatar image")
        {
            ErrorCode = ((int)ApiErrorCode.InvalidAvatar).ToString()
        }
    ]);

    public static bool TryRead(IFormFile file, out byte[] thumbnail)
    {
        thumbnail = null;
        if (file == null)
        {
            return true;
        }

        var png = string.Equals(file.ContentType, "image/png", StringComparison.OrdinalIgnoreCase);
        if (file.Length is < 12 or > AppUserCommand.MaxAvatarBytes ||
            !png && !string.Equals(file.ContentType, "image/jpeg", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        using var stream = file.OpenReadStream();
        Span<byte> header = stackalloc byte[8];
        stream.ReadExactly(header);
        ReadOnlySpan<byte> signature = png ? [137, 80, 78, 71, 13, 10, 26, 10] : [255, 216, 255];
        if (!header.StartsWith(signature))
        {
            return false;
        }

        ReadOnlySpan<byte> trailer = png ? [0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130] : [255, 217];
        stream.Position = file.Length - trailer.Length;
        Span<byte> end = stackalloc byte[trailer.Length];
        stream.ReadExactly(end);
        if (!end.SequenceEqual(trailer))
        {
            return false;
        }

        stream.Position = 0;
        using var codec = SKCodec.Create(stream);
        return codec?.EncodedFormat == (png ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg) &&
            TryCreate(codec, out thumbnail);
    }

    internal static bool TryCreate(SKCodec codec, out byte[] thumbnail)
    {
        thumbnail = null;
        if (codec.Info.Width is < 1 or > MaxSide || codec.Info.Height is < 1 or > MaxSide)
        {
            return false;
        }

        using var bitmap = new SKBitmap(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            return false;
        }

        var side = Math.Min(bitmap.Width, bitmap.Height);
        var crop = SKRect.Create((bitmap.Width - side) / 2f, (bitmap.Height - side) / 2f, side, side);
        using var source = SKImage.FromBitmap(bitmap);
        using var surface = SKSurface.Create(new SKImageInfo(Size, Size));
        surface.Canvas.DrawImage(source, crop, SKRect.Create(Size, Size), new SKSamplingOptions(SKFilterMode.Linear));
        using var image = surface.Snapshot();
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        if (encoded == null || encoded.Size > MaxStoredBytes)
        {
            return false;
        }

        thumbnail = encoded.ToArray();
        return true;
    }
}
