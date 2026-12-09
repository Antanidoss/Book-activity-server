namespace BookActivity.Api;

internal sealed class OpenLibraryRetryException(DateTime retryAt) : HttpRequestException("Open Library requested a later retry.")
{
    public DateTime RetryAt { get; } = retryAt;
}
