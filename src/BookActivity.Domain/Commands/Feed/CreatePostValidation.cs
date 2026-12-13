using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using BookActivity.Domain.Models;
using FluentValidation;

namespace BookActivity.Domain.Commands.Feed;

public sealed class CreatePostValidation : AbstractValidator<CreatePost>
{
    private const string TextProperty = "text";
    private const int MaxParts = 200;

    public CreatePostValidation() : this(null) { }

    internal CreatePostValidation(int? imageCount)
    {
        RuleFor(request => request.Title).NotEmpty().MaximumLength(Post.MaxTitleLength)
            .Must(title => title == null || title.IndexOfAny(['\r', '\n', '\0']) < 0);
        RuleFor(request => request.Preview).MaximumLength(Post.MaxPreviewLength)
            .Must(preview => preview == null || !preview.Contains('\0'));
        RuleFor(request => request.Images).Must(images => images == null ||
            (images.Length <= CreatePost.MaxImages && images.All(image => image is { Length: > 0 and <= CreatePost.MaxImageBytes })));
        RuleFor(request => request.Cover).Must(cover => cover == null || cover.Length is > 0 and <= CreatePost.MaxImageBytes);
        RuleFor(request => request.Content).Must((post, content) => !string.IsNullOrWhiteSpace(content) &&
            content.Length <= 30000 && ValidContent(content, imageCount ?? post.Images?.Length ?? 0));
    }

    private static bool ValidContent(string content, int illustrationCount)
    {
        try
        {
            // A nested list adds a list object, an items array, and an item array.
            using var json = JsonDocument.Parse(content, new JsonDocumentOptions { MaxDepth = 3 * MaxParts + 2 });
            var referencedImages = new HashSet<int>();
            var hasText = false;
            var partCount = 0;

            bool ValidParts(JsonElement parts)
            {
                if (parts.ValueKind != JsonValueKind.Array || parts.GetArrayLength() == 0)
                    return false;

                foreach (var part in parts.EnumerateArray())
                {
                    if (++partCount > MaxParts || part.ValueKind != JsonValueKind.Object)
                        return false;

                    if (part.TryGetProperty("list", out var list))
                    {
                        if (list.ValueKind != JsonValueKind.String || list.GetString() is not ("ordered" or "bullet") ||
                            part.EnumerateObject().Count() != 2 || !part.TryGetProperty("items", out var items) ||
                            items.ValueKind != JsonValueKind.Array || items.GetArrayLength() == 0 ||
                            !items.EnumerateArray().All(ValidParts))
                            return false;

                        continue;
                    }

                    if (part.TryGetProperty("imageIndex", out var image))
                    {
                        if (part.EnumerateObject().Count() != 1 || image.ValueKind != JsonValueKind.Number ||
                            !image.TryGetInt32(out var index) || index < 0 || index >= illustrationCount || !referencedImages.Add(index))
                            return false;

                        continue;
                    }

                    if (!part.TryGetProperty(TextProperty, out var text) || text.ValueKind != JsonValueKind.String)
                        return false;

                    hasText |= !string.IsNullOrWhiteSpace(text.GetString());
                    foreach (var property in part.EnumerateObject())
                        if (property.Name != TextProperty &&
                            ((property.Name != "bold" && property.Name != "italic" && property.Name != "heading" && property.Name != "quote") ||
                             property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)))
                            return false;
                }

                return true;
            }

            return ValidParts(json.RootElement) && hasText && referencedImages.Count == illustrationCount;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
