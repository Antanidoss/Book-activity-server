using System.Text.Json;
using FluentValidation;

namespace BookActivity.Domain.Commands.Feed;

public sealed class CreatePostValidation : AbstractValidator<CreatePost>
{
    private const string TextProperty = "text";

    public CreatePostValidation()
    {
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
                        ((property.Name != "bold" && property.Name != "italic" && property.Name != "heading") ||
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
