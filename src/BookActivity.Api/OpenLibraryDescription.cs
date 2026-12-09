using System.Text.Json;

namespace BookActivity.Api;

internal sealed record OpenLibraryDescription(string Key, JsonElement Description);
