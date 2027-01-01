using Microsoft.AspNetCore.WebUtilities;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BookActivity.Domain.Commands.AppUserCommands;

internal static class TelegramLaunch
{
    // https://core.telegram.org/bots/webapps#validating-data-received-via-the-mini-app
    public static string Verify(string data, string botToken, DateTimeOffset now)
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
            return user.RootElement.ValueKind == JsonValueKind.Object &&
                user.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number &&
                id.TryGetInt64(out var key) && key > 0 ? key.ToString(CultureInfo.InvariantCulture) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
