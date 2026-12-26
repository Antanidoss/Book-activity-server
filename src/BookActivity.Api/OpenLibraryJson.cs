using System.Text.Json;

namespace BookActivity.Api;

internal static class OpenLibraryJson
{
    internal static JsonElement Field(this JsonElement row, string name) =>
        row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) ? value : default;

    internal static string Text(this JsonElement row, string name) =>
        row.Field(name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    internal static IEnumerable<JsonElement> Items(this JsonElement row, string name) =>
        row.Field(name) is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : [];

    internal static string[] Strings(this JsonElement row, string name) =>
        row.Items(name).Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()).ToArray();

    internal static string DescriptionText(this JsonElement row) =>
        new OpenLibraryDescription(row.Text("key"), row.Field("description")).ReadText();
}
