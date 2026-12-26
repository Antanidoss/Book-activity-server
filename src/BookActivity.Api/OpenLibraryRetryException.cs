using System.Net;

namespace BookActivity.Api;

internal sealed class OpenLibraryRetryException(DateTime retryAt, HttpStatusCode statusCode)
    : HttpRequestException("Open Library requested a later retry.", null, statusCode)
{
    public DateTime RetryAt { get; } = retryAt;
}
