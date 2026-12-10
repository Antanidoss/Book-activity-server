using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Models;
using Microsoft.AspNetCore.Http;
using StbImageNext.Decoders;

namespace BookActivity.Domain.Commands.Feed;

internal static class PostImageReader
{
    public static async Task<(PostImage Image, PostError Error)> ReadAsync(IFormFile file, CancellationToken ct)
    {
        if (file is not { Length: > 0 and <= CreatePost.MaxImageBytes })
            return (null, PostError.ImageSize);

        var data = new byte[checked((int)file.Length)];
        await using var upload = file.OpenReadStream();
        await upload.ReadExactlyAsync(data, ct);
        using var stream = new MemoryStream(data, writable: false);
        try
        {
            var png = PngDecoder.Test(stream);
            if (!png && !JpgDecoder.Test(stream))
                return (null, PostError.ImageFormat);

            var info = png ? PngDecoder.Info(stream) : JpgDecoder.Info(stream);
            if (info.Width <= 0 || info.Height <= 0)
                return (null, PostError.DamagedImage);
            if ((long)info.Width * info.Height > 24_000_000)
                return (null, PostError.ImageResolution);

            stream.Position = 0;
            _ = png ? PngDecoder.Decode(stream) : JpgDecoder.Decode(stream);
            return (new PostImage { ContentType = png ? "image/png" : "image/jpeg", Data = data }, PostError.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The decoder reports malformed image data with several exception types.
            return (null, PostError.DamagedImage);
        }
    }
}
