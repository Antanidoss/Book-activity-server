using System.Text.Json;
using BookActivity.Domain.Models;

namespace BookActivity.Api;

internal sealed record OpenLibraryDescription(string Key, JsonElement Description)
{
    public string ReadText()
    {
        var value = Description;
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("value", out var nested))
        {
            value = nested;
        }

        var text = value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null;
        return text is { Length: > 0 and <= Book.MaxDescriptionLength } && !text.Contains('\0') ? text : null;
    }
}
