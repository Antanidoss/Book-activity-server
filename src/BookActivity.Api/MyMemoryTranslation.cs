using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using System.Web;

namespace BookActivity.Api;

internal sealed class MyMemoryTranslation(HttpClient http)
{
    public bool QuotaFinished
    {
        get; private set;
    }

    public async Task<string> TranslateAsync(Uri address, string original, CancellationToken ct)
    {
        var result = new StringBuilder();
        var language = "autodetect";
        var endpoint = new UriBuilder(address);
        var query = HttpUtility.ParseQueryString(endpoint.Query);
        foreach (var chunk in Split(original))
        {
            query["langpair"] = $"{language}|ru";
            query["q"] = chunk.Trim();
            endpoint.Query = query.ToString();
            using var response = await http.GetAsync(endpoint.Uri, ct);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                QuotaFinished = true;
                return null;
            }

            response.EnsureSuccessStatusCode();
            var payload = await response.Content.ReadFromJsonAsync<Reply>(ct);
            if (payload == null)
                return null;

            if (payload.QuotaFinished || payload.ResponseStatus == 429)
            {
                QuotaFinished = true;
                return null;
            }

            if (payload.ResponseStatus != 200 || string.IsNullOrWhiteSpace(payload.ResponseData?.TranslatedText))
                return null;

            if (!string.IsNullOrWhiteSpace(payload.ResponseData.DetectedLanguage))
                language = payload.ResponseData.DetectedLanguage;

            result.Append(WebUtility.HtmlDecode(payload.ResponseData.TranslatedText).Trim());
            result.Append(chunk.AsSpan(chunk.TrimEnd().Length));
        }

        return result.ToString().Trim();
    }

    // The API limits q to 500 UTF-8 bytes. Prefer sentence and word boundaries.
    private static IEnumerable<string> Split(string text)
    {
        var start = 0;
        while (start < text.Length)
        {
            var end = start;
            var bytes = 0;
            var wordEnd = start;
            var sentenceEnd = start;
            foreach (var rune in text.AsSpan(start).EnumerateRunes())
            {
                bytes += rune.Utf8SequenceLength;
                if (bytes > 500)
                    break;

                end += rune.Utf16SequenceLength;
                if (Rune.IsWhiteSpace(rune))
                {
                    wordEnd = end;
                    if (rune.Value == '\n' || (end > start + 1 && text[end - 2] is '.' or '!' or '?'))
                        sentenceEnd = end;
                }
            }

            if (end < text.Length && wordEnd > start)
                end = sentenceEnd > start ? sentenceEnd : wordEnd;

            // Keep the separator with the translated chunk even when it falls just beyond the byte limit.
            // Only the trimmed text is sent to the provider.
            while (end < text.Length && char.IsWhiteSpace(text[end]))
                end++;

            var chunk = text[start..end];
            if (!string.IsNullOrWhiteSpace(chunk))
                yield return chunk;

            start = end;
        }
    }

    private sealed record Reply([property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] int ResponseStatus,
        bool QuotaFinished, Translation ResponseData);

    private sealed record Translation(string TranslatedText, string DetectedLanguage);
}
