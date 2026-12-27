using System.Net.Http.Headers;

namespace BookActivity.Api;

internal sealed class GoogleBooksPauseException(HttpResponseMessage response)
    : HttpRequestException("Google Books requests paused.", null, response.StatusCode)
{
    private readonly RetryConditionHeaderValue retry = response.Headers.RetryAfter;

    public DateTime ResumeAt(DateTime now)
    {
        var minimum = now.AddHours(1);
        var requested = retry?.Date?.UtcDateTime ?? now.Add(retry?.Delta ?? TimeSpan.Zero);
        return requested > minimum ? requested : minimum;
    }
}
