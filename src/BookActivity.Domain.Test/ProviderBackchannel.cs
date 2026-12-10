using Microsoft.AspNetCore.WebUtilities;
using System.Net;
using System.Net.Http.Json;

namespace BookActivity.Domain.Test;

internal sealed class ProviderBackchannel(string provider, string apiUrl) : HttpMessageHandler
{
    public string Callback => apiUrl + "/signin-" + provider.ToLowerInvariant();
    public string Key { get; set; } = "existing-reader";
    public string Email { get; set; } = "test@example.com";
    public int TokenRequests
    {
        get; private set;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.Method == HttpMethod.Post)
        {
            TokenRequests++;
            var form = QueryHelpers.ParseQuery(await request.Content.ReadAsStringAsync(ct));
            Assert.That(form["redirect_uri"].ToString(), Is.EqualTo(Callback));
            Assert.That(form["code_verifier"].ToString(), Is.Not.Empty);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { access_token = "test-access", token_type = "Bearer" })
            };
        }

        Assert.That(request.Headers.Authorization.Parameter, Is.EqualTo("test-access"));
        Assert.That(request.Headers.Authorization.Scheme, Is.EqualTo(provider == "Google" ? "Bearer" : "OAuth"));
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = provider == "Google"
                ? JsonContent.Create(new
                {
                    sub = Key,
                    email = Email,
                    email_verified = true
                })
                : JsonContent.Create(new
                {
                    id = Key,
                    default_email = Email
                })
        };
    }
}
