using System.Globalization;
using System.Security.Claims;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace BookActivity.Api;

internal static class TelegramAuthentication
{
    internal const string Authority = "https://oauth.telegram.org";
    private const string CallbackPath = "/signin-telegram";

    internal static void Configure(AuthenticationBuilder auth, string id, string secret, string client, Uri api)
    {
        var callback = api == null ? null : api.AbsoluteUri.TrimEnd('/') + CallbackPath;
        auth.AddOpenIdConnect(ExternalAuthentication.Telegram, options =>
        {
            options.Authority = Authority;
            options.ClientId = id;
            options.ClientSecret = secret;
            options.CallbackPath = CallbackPath;
            options.ResponseType = OpenIdConnectResponseType.Code;
            options.ResponseMode = OpenIdConnectResponseMode.Query;
            options.UsePkce = true;
            options.SignInScheme = IdentityConstants.ExternalScheme;
            options.RemoteSignOutPath = PathString.Empty;
            options.SignedOutCallbackPath = PathString.Empty;
            options.MapInboundClaims = false;
            options.TokenValidationParameters.ValidAlgorithms = [SecurityAlgorithms.RsaSha256];
            options.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);
            options.CorrelationCookie.Name = "__Host-BookActivity.TelegramCorrelation.";
            options.CorrelationCookie.Path = "/";
            options.NonceCookie.Name = "__Host-BookActivity.TelegramNonce.";
            options.NonceCookie.Path = "/";
            options.BackchannelHttpHandler = new TelegramTokenHandler(id, secret);
            options.Events.OnRedirectToIdentityProvider = context =>
            {
                context.ProtocolMessage.RedirectUri = PublicOAuthHandler.Callback(callback,
                    context.ProtocolMessage.RedirectUri);
                return Task.CompletedTask;
            };
            options.Events.OnAuthorizationCodeReceived = context =>
            {
                context.TokenEndpointRequest.ClientSecret = null;
                return Task.CompletedTask;
            };
            options.Events.OnTokenValidated = context =>
            {
                // Telegram's OIDC sub is not the numeric Bot API / Mini App user ID.
                var value = context.Principal.FindFirstValue("id");
                if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var key) || key <= 0)
                {
                    context.Fail("Missing Telegram user ID.");
                    return Task.CompletedTask;
                }

                var claim = new Claim(ClaimTypes.NameIdentifier, key.ToString(CultureInfo.InvariantCulture));
                context.Principal = new ClaimsPrincipal(new ClaimsIdentity([claim], ExternalAuthentication.Telegram));
                return Task.CompletedTask;
            };
            options.Events.OnTicketReceived = context => ExternalAuthentication.Complete(context, client, true);
            options.Events.OnRemoteFailure = context =>
            {
                context.Response.Redirect(ExternalAuthentication.Destination(client, context.Properties,
                    ApiErrorCode.ExternalLoginFailed));
                context.HandleResponse();
                return Task.CompletedTask;
            };
        });
    }
}
