using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Models;
using FluentValidation;
using Microsoft.AspNetCore.Http;

namespace BookActivity.Domain.Commands.Stories;

internal sealed class SaveStoryValidator : AbstractValidator<SaveStory>
{
    private const string ImagePrefix = "data:image/jpeg;base64,";
    private const int MaxImageBytes = 350 * 1024;

    public SaveStoryValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Input).MustAsync(IsValidAsync);
    }

    private static async Task<bool> IsValidAsync(StoryInput input, CancellationToken ct)
    {
        if (input == null || input.Theme is < 0 or > 3 || input.Target is < 0 or > 4 ||
            input.Version is < 0 or int.MaxValue || input.Slides is not { Length: >= 1 and <= 10 })
        {
            return false;
        }

        // PostgreSQL timestamps have microsecond precision.
        var draft = input.StartsAt == null && input.EndsAt == null;
        if (!draft && (input.StartsAt is not { Kind: DateTimeKind.Utc } start ||
            input.EndsAt is not { Kind: DateTimeKind.Utc } end || start.Ticks / 10 >= end.Ticks / 10))
        {
            return false;
        }

        bool ValidText(string value, int limit) =>
            (draft || !string.IsNullOrWhiteSpace(value)) &&
            (value == null || value.Length <= limit && !value.Contains('\0'));

        if (!ValidText(input.Title, Story.MaxTitleLength))
        {
            return false;
        }

        foreach (var slide in input.Slides)
        {
            if (slide == null || !ValidText(slide.Title, 65) || !ValidText(slide.Text, 160) ||
                slide.Image != null && !await ValidImageAsync(slide.Image, ct))
            {
                return false;
            }
        }

        return true;
    }

    private static async Task<bool> ValidImageAsync(string image, CancellationToken ct)
    {
        if (!image.StartsWith(ImagePrefix, StringComparison.Ordinal) ||
            image.Length > ImagePrefix.Length + (MaxImageBytes + 2) / 3 * 4)
        {
            return false;
        }

        var encoded = image.AsSpan(ImagePrefix.Length);
        var bytes = new byte[Math.Min(MaxImageBytes, encoded.Length / 4 * 3)];
        if (encoded.ContainsAny(" \t\r\n") || !Convert.TryFromBase64Chars(encoded, bytes, out var length) ||
            length < 4 || bytes[0] != 0xff || bytes[1] != 0xd8 ||
            bytes[length - 2] != 0xff || bytes[length - 1] != 0xd9)
        {
            return false;
        }

        using var stream = new MemoryStream(bytes, 0, length, writable: false);
        var file = new FormFile(stream, 0, length, "image", "slide.jpg");
        var result = await PostImageReader.ReadAsync(file, optimize: false, ct);

        return result.Error == PostError.None;
    }
}
