using BookActivity.Domain.Commands.Feed;
using MediatR;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;
using SkiaSharp;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Diary;

internal sealed class ReadingStoryCards : IRequestHandler<PrepareReadingStory, (Guid, PostError)>,
    IRequestHandler<GetReadingStory, byte[]>, ISystemClock, IDisposable
{
    private readonly MemoryCache _images;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _decoders = new(2);

    public ReadingStoryCards(TimeProvider clock)
    {
        _clock = clock;
        _images = new MemoryCache(new MemoryCacheOptions { SizeLimit = 32 * 1024 * 1024, Clock = this });
    }

    DateTimeOffset ISystemClock.UtcNow => _clock.GetUtcNow();

    public async Task<(Guid, PostError)> Handle(PrepareReadingStory request, CancellationToken ct)
    {
        await _decoders.WaitAsync(ct);
        try
        {
            // Never serve uploaded bytes or metadata directly from the API origin.
            using var stream = request.Image.OpenReadStream();
            using var codec = SKCodec.Create(stream);
            if (codec?.EncodedFormat != SKEncodedImageFormat.Png ||
                codec.Info.Width != 1080 || codec.Info.Height != 1920)
            {
                return (default, PostError.ImageFormat);
            }

            using var bitmap = new SKBitmap(codec.Info.Width, codec.Info.Height,
                SKColorType.Rgba8888, SKAlphaType.Premul);
            if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            {
                return (default, PostError.DamagedImage);
            }

            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            if (png == null || png.Size > PrepareReadingStory.MaxBytes)
            {
                return (default, PostError.ImageProcessing);
            }

            ct.ThrowIfCancellationRequested();
            var key = Guid.NewGuid();
            _images.Set(key, png.ToArray(), new MemoryCacheEntryOptions()
                .SetSize(png.Size)
                .SetAbsoluteExpiration(TimeSpan.FromMinutes(5)));
            return _images.TryGetValue(key, out _) ? (key, PostError.None) : (default, PostError.ImageProcessing);
        }
        finally
        {
            _decoders.Release();
        }
    }

    public Task<byte[]> Handle(GetReadingStory request, CancellationToken ct) =>
        Task.FromResult(_images.Get<byte[]>(request.Key));

    public void Dispose()
    {
        _images.Dispose();
        _decoders.Dispose();
    }
}
