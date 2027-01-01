using System.Net.Http.Headers;
using System.Text;

namespace BookActivity.Api;

// Telegram requires client_secret_basic. Never send credentials with discovery or JWKS requests.
internal sealed class TelegramTokenHandler(string id, string secret)
    : DelegatingHandler(new HttpClientHandler { AllowAutoRedirect = false })
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.Method == HttpMethod.Post &&
            request.RequestUri.AbsoluteUri == TelegramAuthentication.Authority + "/token")
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{id}:{secret}")));
        }

        return base.SendAsync(request, ct);
    }
}
