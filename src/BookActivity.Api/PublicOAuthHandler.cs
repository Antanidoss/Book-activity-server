using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.Extensions.Options;

namespace BookActivity.Api;

// Render may strip the public /api prefix before forwarding to ASP.NET Core.
internal sealed class PublicOAuthHandler(IOptionsMonitor<PublicOAuthOptions> options, ILoggerFactory logger,
    UrlEncoder encoder) : OAuthHandler<PublicOAuthOptions>(options, logger, encoder)
{
    protected override string BuildChallengeUrl(AuthenticationProperties properties, string redirectUri) =>
        base.BuildChallengeUrl(properties, Callback(redirectUri));

    protected override Task<OAuthTokenResponse> ExchangeCodeAsync(OAuthCodeExchangeContext context) =>
        base.ExchangeCodeAsync(new OAuthCodeExchangeContext(context.Properties, context.Code, Callback(context.RedirectUri)));

    private string Callback(string redirectUri) => Callback(Options.PublicCallback, redirectUri);

    internal static string Callback(string publicCallback, string redirectUri)
    {
        if (publicCallback != null)
        {
            return publicCallback;
        }

        var local = new Uri(redirectUri);
        if (!local.IsLoopback || local.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Direct local OAuth sign-in requires an HTTPS loopback API.");

        return redirectUri;
    }
}
