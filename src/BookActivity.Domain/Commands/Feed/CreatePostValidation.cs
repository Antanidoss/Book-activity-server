using System.Linq;
using System.Text.Json;
using BookActivity.Domain.Models;
using FluentValidation;

namespace BookActivity.Domain.Commands.Feed;

public sealed class CreatePostValidation : AbstractValidator<CreatePost>
{
    private const string TextProperty = "text";

    public CreatePostValidation()
    {
        RuleFor(request => request.Title).NotEmpty().MaximumLength(Post.MaxTitleLength)
            .Must(title => title == null || title.IndexOfAny(['\r', '\n', '\0']) < 0);
        RuleFor(request => request.Preview).NotEmpty().MaximumLength(Post.MaxPreviewLength)
            .Must(preview => preview == null || !preview.Contains('\0'));
        RuleFor(request => request.Images).Must(images => images == null ||
            (images.Length <= CreatePost.MaxImages && images.All(image => image is { Length: > 0 and <= CreatePost.MaxImageBytes })));
        RuleFor(request => request.CoverIndex).Must((post, index) => post.Images is { Length: > 0 }
            ? index >= 0 && index < post.Images.Length
            : index == null);
        RuleFor(request => request.Content)
            .Must(content => !string.IsNullOrWhiteSpace(content) && content.Length <= 30000 && ValidContent(content));
    }

    private static bool ValidContent(string content)
    {
        try
        {
            using var json = JsonDocument.Parse(content);
            if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() is 0 or > 200)
                return false;

            var hasText = false;
            foreach (var part in json.RootElement.EnumerateArray())
            {
                if (part.ValueKind != JsonValueKind.Object ||
                    !part.TryGetProperty(TextProperty, out var text) || text.ValueKind != JsonValueKind.String)
                    return false;

                hasText |= !string.IsNullOrWhiteSpace(text.GetString());
                foreach (var property in part.EnumerateObject())
                    if (property.Name != TextProperty &&
                        ((property.Name != "bold" && property.Name != "italic" && property.Name != "heading" && property.Name != "quote") ||
                         property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)))
                        return false;
            }

            return hasText;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
