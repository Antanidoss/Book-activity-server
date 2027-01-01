using Microsoft.AspNetCore.WebUtilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BookActivity.Domain.Commands.AppUserCommands;

internal sealed record TelegramLaunch(string Key, string Label, string Start, DateTimeOffset Expires)
{
    // https://core.telegram.org/bots/webapps#validating-data-received-via-the-mini-app
    public static TelegramLaunch Verify(string data, string botToken, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(botToken) || string.IsNullOrEmpty(data) || data.Length > 16384)
        {
            return null;
        }

        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in new QueryStringEnumerable(data))
        {
            var name = pair.DecodeName().ToString();
            var value = pair.DecodeValue().ToString();
            if (name.Length == 0 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_') ||
                value.AsSpan().ContainsAny('\r', '\n') || !fields.TryAdd(name, value))
            {
                return null;
            }
        }

        Span<byte> hash = stackalloc byte[32];
        if (!fields.Remove("hash", out var hex) || hex.Length != 64 ||
            Convert.FromHexString(hex, hash, out _, out _) != System.Buffers.OperationStatus.Done ||
            !fields.TryGetValue("user", out var json) || !fields.TryGetValue("auth_date", out var date) ||
            !long.TryParse(date, NumberStyles.None, CultureInfo.InvariantCulture, out var issued) ||
            issued < now.AddMinutes(-15).ToUnixTimeSeconds() || issued > now.AddSeconds(30).ToUnixTimeSeconds())
        {
            return null;
        }

        var check = string.Join('\n', fields.Select(p => $"{p.Key}={p.Value}"));
        var secret = HMACSHA256.HashData("WebAppData"u8, Encoding.UTF8.GetBytes(botToken));
        if (!CryptographicOperations.FixedTimeEquals(hash, HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(check))))
        {
            return null;
        }

        try
        {
            using var user = JsonDocument.Parse(json);
            var root = user.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out var id) ||
                id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out var key) || key <= 0)
            {
                return null;
            }

            var number = key.ToString(CultureInfo.InvariantCulture);
            var label = root.TryGetProperty("username", out var name) && name.ValueKind == JsonValueKind.String &&
                name.GetString() is { Length: > 0 and <= 64 } username &&
                username.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? $"@{username} ({number})" : number;
            fields.TryGetValue("start_param", out var start);
            return new(number, label, start?.Length <= 64 ? start : null,
                DateTimeOffset.FromUnixTimeSeconds(issued).AddMinutes(15));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
