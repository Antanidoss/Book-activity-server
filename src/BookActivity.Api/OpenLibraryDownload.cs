using System.Net;
using System.Net.Http.Headers;

namespace BookActivity.Api;

internal static class OpenLibraryDownload
{
    public static async Task DownloadAsync(HttpClient client, Uri url, string path, CancellationToken ct)
    {
        var tagPath = path + ".etag";
        string etag = File.Exists(tagPath) ? await File.ReadAllTextAsync(tagPath, ct) : null;
        if (!EntityTagHeaderValue.TryParse(etag, out var savedTag) || savedTag.IsWeak)
            etag = null;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var offset = File.Exists(path) ? new FileInfo(path).Length : 0;
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (offset > 0 && etag != null)
                {
                    request.Headers.Range = new RangeHeaderValue(offset, null);
                    request.Headers.IfRange = new RangeConditionHeaderValue(new EntityTagHeaderValue(etag));
                }
                else
                    offset = 0;

                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && offset > 0)
                {
                    File.Delete(path);
                    File.Delete(tagPath);
                    etag = null;
                    throw new IOException("Open Library rejected the saved range; restarting download.");
                }

                response.EnsureSuccessStatusCode();
                if (response.StatusCode == HttpStatusCode.PartialContent)
                {
                    var range = response.Content.Headers.ContentRange;
                    if (offset == 0 || range?.From != offset || !range.HasLength || !range.HasRange ||
                        response.Headers.ETag?.ToString() != etag)
                    {
                        File.Delete(path);
                        File.Delete(tagPath);
                        etag = null;
                        throw new InvalidDataException("Open Library returned an invalid partial response.");
                    }
                }
                else
                    offset = 0;

                var responseTag = response.Headers.ETag;
                etag = responseTag is { IsWeak: false } ? responseTag.ToString() : null;
                await using var output = new FileStream(path, offset == 0 ? FileMode.Create : FileMode.Append,
                    FileAccess.Write, FileShare.None, 81920, useAsync: true);
                if (etag == null)
                    File.Delete(tagPath);
                else
                    await File.WriteAllTextAsync(tagPath, etag, ct);
                await using var input = await response.Content.ReadAsStreamAsync(ct);
                await input.CopyToAsync(output, ct);
                if (response.Content.Headers.ContentLength is long length && output.Length - offset != length)
                    throw new IOException("Open Library download ended before the expected length.");
                if (response.Content.Headers.ContentRange?.Length is long total && output.Length != total)
                    throw new IOException("Open Library returned an incomplete range.");
                return;
            }
            catch (Exception error) when (error is IOException or HttpRequestException &&
                attempt < 2 && !ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt + 1), ct);
            }
        }
    }
}
