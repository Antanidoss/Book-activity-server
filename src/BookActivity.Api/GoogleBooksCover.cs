using System.Net;
using System.Text.Json;
using SkiaSharp;

namespace BookActivity.Api;

internal static class GoogleBooksCover
{
    private const string Search = "https://www.googleapis.com/books/v1/volumes?maxResults=5" +
        "&fields=totalItems,items(volumeInfo(industryIdentifiers,imageLinks))&q=isbn:";

    public static async Task<bool> AvailableAsync(HttpClient http, string apiKey, string isbn, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Search + isbn);
        request.Headers.Add("X-Goog-Api-Key", apiKey);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden
            or HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest)
        {
            throw new GoogleBooksPauseException(response);
        }

        response.EnsureSuccessStatusCode();
        var data = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (data.Field("items").ValueKind != JsonValueKind.Array &&
            !(data.Field("totalItems") is { ValueKind: JsonValueKind.Number } count && count.GetInt32() == 0))
        {
            throw new InvalidDataException("Incomplete Google Books response.");
        }

        var match = data.Items("items").Select(item => item.Field("volumeInfo")).Any(info =>
            info.Items("industryIdentifiers").Any(id => id.Text("type") is "ISBN_10" or "ISBN_13" &&
                id.Text("identifier") == isbn) &&
            (info.Field("imageLinks").Text("thumbnail") ?? info.Field("imageLinks").Text("smallThumbnail"))
                is { Length: > 0 });
        if (!match)
        {
            return false;
        }

        // Probe the same public ISBN URL as the browser. Never follow URLs supplied in metadata.
        var url = $"https://books.google.com/books/content?vid=ISBN{isbn}" +
            "&printsec=frontcover&img=1&zoom=1&source=gbs_api";
        using var image = await http.GetAsync(url, ct);
        if (image.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new GoogleBooksPauseException(image);
        }

        if (image.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden)
        {
            return false;
        }

        image.EnsureSuccessStatusCode();
        // Both Google "no cover" images return 200 with a 30-second lifetime.
        if (image.Headers.CacheControl?.MaxAge <= TimeSpan.FromSeconds(30))
        {
            return false;
        }

        using var codec = SKCodec.Create(await image.Content.ReadAsStreamAsync(ct));
        if (codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png) ||
            codec.Info.Width is < 50 or > 2048 || codec.Info.Height is < 60 or > 2048)
        {
            return false;
        }

        using var bitmap = new SKBitmap(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        return codec.GetPixels(bitmap.Info, bitmap.GetPixels()) == SKCodecResult.Success;
    }
}
