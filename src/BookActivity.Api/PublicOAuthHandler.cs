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
        base.BuildChallengeUrl(properties, Options.PublicCallback);

    protected override Task<OAuthTokenResponse> ExchangeCodeAsync(OAuthCodeExchangeContext context) =>
        base.ExchangeCodeAsync(new OAuthCodeExchangeContext(context.Properties, context.Code, Options.PublicCallback));
}
