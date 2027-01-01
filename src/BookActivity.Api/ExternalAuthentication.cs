using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using BookActivity.Api.Middleware;
using BookActivity.Domain.Models;
using BookActivity.Domain.Commands.AppUserCommands;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;

namespace BookActivity.Api;

internal static class ExternalAuthentication
{
    internal const string Telegram = "Telegram";
    internal const string TelegramSignup = "telegramSignup";
    internal const string TelegramRequest = "telegramRequest";
    private const string TelegramPage = "/telegram";
    internal const string PendingYandex = "pendingYandex";
    internal const string LinkUserId = "linkUserId";
    internal const string Remember = "remember";
    internal const string ReturnTo = "returnTo";

    internal static string Destination(string client, AuthenticationProperties properties, ApiErrorCode? error,
        string signup = null)
    {
        if (properties?.Items.ContainsKey(TelegramRequest) == true)
        {
            return QueryHelpers.AddQueryString(client + TelegramPage, "errorCode", ((int)error.Value).ToString());
        }

        var link = properties?.Items.ContainsKey(LinkUserId) == true;
        var url = client + (link ? "/settings" : "/login");
        url = (signup, error) switch
        {
            (not null, _) => QueryHelpers.AddQueryString(url, TelegramSignup, signup),
            (_, ApiErrorCode code) => QueryHelpers.AddQueryString(url, "errorCode", ((int)code).ToString()),
            _ => QueryHelpers.AddQueryString(url, "external", "success")
        };

        if (!link && properties?.Items.TryGetValue(ReturnTo, out var returnTo) == true)
            url = QueryHelpers.AddQueryString(url, ReturnTo, returnTo);
        return url;
    }

    public static void Configure(IServiceCollection services, IConfiguration configuration)
    {
        services.ConfigureExternalCookie(options =>
        {
            options.Cookie.Name = "__Host-BookActivity.Pending";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.None;
            options.Cookie.Path = "/";
            options.SlidingExpiration = false;
        });
        var authentication = services.AddAuthentication();
        foreach (var provider in new[] { "Google", "Yandex", Telegram })
        {
            var section = configuration.GetSection($"Authentication:{provider}");
            var id = section["ClientId"];
            var secret = section["ClientSecret"];
            if (string.IsNullOrWhiteSpace(id) && string.IsNullOrWhiteSpace(secret))
                continue;

            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret))
                throw new InvalidOperationException($"Set both ClientId and ClientSecret for {provider}.");

            var client = TrustedOriginMiddleware.GetOrigin(configuration);
            var apiUrl = configuration["Authentication:PublicApiUrl"];
            if (string.IsNullOrWhiteSpace(apiUrl))
                apiUrl = new Uri(client).IsLoopback ? null : client + "/api";

            Uri api = null;
            if (apiUrl != null && (!Uri.TryCreate(apiUrl, UriKind.Absolute, out api)
                || api.Scheme != "https" || api.UserInfo.Length != 0 || api.Query.Length != 0 || api.Fragment.Length != 0))
                throw new InvalidOperationException("The public OAuth callback must use an HTTPS API base URL.");

            if (provider == Telegram)
            {
                TelegramAuthentication.Configure(authentication, id, secret, client, api);
                continue;
            }

            var google = provider == "Google";
            authentication.AddOAuth<PublicOAuthOptions, PublicOAuthHandler>(provider, provider, options =>
            {
                options.ClientId = id;
                options.ClientSecret = secret;
                options.CallbackPath = google ? "/signin-google" : "/signin-yandex";
                if (api != null)
                    options.PublicCallback = api.AbsoluteUri.TrimEnd('/') + options.CallbackPath;
                options.AuthorizationEndpoint = google
                    ? "https://accounts.google.com/o/oauth2/v2/auth" : "https://oauth.yandex.ru/authorize";
                options.TokenEndpoint = google ? "https://oauth2.googleapis.com/token" : "https://oauth.yandex.ru/token";
                options.UserInformationEndpoint = google
                    ? "https://openidconnect.googleapis.com/v1/userinfo" : "https://login.yandex.ru/info?format=json";
                if (google)
                    options.Scope.Add("openid");
                options.Scope.Add(google ? "email" : "login:email");
                options.UsePkce = true;
                options.CorrelationCookie.Name = "__Host-BookActivity.Correlation.";
                options.CorrelationCookie.Path = "/";
                options.SignInScheme = IdentityConstants.ExternalScheme;

                options.Events.OnRedirectToAuthorizationEndpoint = context =>
                    context.Response.WriteAsJsonAsync(new
                    {
                        url = context.RedirectUri
                    }, context.HttpContext.RequestAborted);
                options.Events.OnCreatingTicket = context => LoadProfile(context, google);
                options.Events.OnTicketReceived = context => Complete(context, client, !string.IsNullOrWhiteSpace(configuration["AdminAddress"]));
                options.Events.OnRemoteFailure = context =>
                {
                    var destination = Destination(client, context.Properties, ApiErrorCode.ExternalLoginFailed);
                    context.Response.Redirect(destination);
                    context.HandleResponse();
                    return Task.CompletedTask;
                };
            });
        }
    }

    private static async Task LoadProfile(OAuthCreatingTicketContext context, bool google)
    {
        var ct = context.HttpContext.RequestAborted;
        using var request = new HttpRequestMessage(HttpMethod.Get, context.Options.UserInformationEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue(google ? "Bearer" : "OAuth", context.AccessToken);
        using var response = await context.Backchannel.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();

        using var profile = await response.Content.ReadFromJsonAsync<JsonDocument>(ct);
        var data = profile.RootElement;
        var key = data.GetProperty(google ? "sub" : "id").GetString();
        context.Identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, key));
        var acceptEmail = !google || (data.TryGetProperty("email_verified", out var verified)
            && verified.ValueKind == JsonValueKind.True);
        if (acceptEmail && data.TryGetProperty(google ? "email" : "default_email", out var email)
            && email.ValueKind == JsonValueKind.String)
            context.Identity.AddClaim(new Claim(ClaimTypes.Email, email.GetString()));
    }

    internal static async Task Complete(TicketReceivedContext context, string client, bool rejectAdmin)
    {
        var properties = context.Properties.Items;
        if (properties.TryGetValue(TelegramRequest, out var request))
        {
            var result = await context.HttpContext.RequestServices.GetRequiredService<ISender>()
                .Send(new TelegramBrowserLogin(context.Scheme.Name,
                    context.Principal.FindFirstValue(ClaimTypes.NameIdentifier), request),
                    context.HttpContext.RequestAborted);
            context.Response.Redirect(result.Error.HasValue
                ? Destination(client, context.Properties, result.Error)
                : QueryHelpers.AddQueryString(client + TelegramPage, "confirm", result.Nonce));
            context.HandleResponse();
            return;
        }

        properties.TryGetValue(LinkUserId, out var expected);
        var session = await context.HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        var current = session.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        ApiErrorCode? error = ApiErrorCode.ExternalLoginFailed;
        if (current == expected)
        {
            var command = new ExternalLogin(context.Scheme.Name,
                context.Principal.FindFirstValue(ClaimTypes.NameIdentifier),
                context.Principal.FindFirstValue(ClaimTypes.Email),
                expected == null ? null : Guid.Parse(expected), properties.ContainsKey(Remember), rejectAdmin,
                SignedInAt: LoginSession.SignedInAt(session.Properties));
            error = await context.HttpContext.RequestServices.GetRequiredService<ISender>()
                .Send(command, context.HttpContext.RequestAborted);
        }

        string signup = null;
        if (context.Scheme.Name == Telegram && error == ApiErrorCode.ExternalAccountNeedsLink)
        {
            signup = Guid.NewGuid().ToString("N");
        }

        if (signup != null || error == ApiErrorCode.ExternalEmailRequired)
        {
            var pending = new AuthenticationProperties
            {
                ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(signup == null ? 20 : 5),
                AllowRefresh = false
            };
            pending.Items[signup == null ? PendingYandex : TelegramSignup] = signup ?? "true";
            if (properties.ContainsKey(Remember))
            {
                pending.Items[Remember] = "true";
            }

            await context.HttpContext.SignInAsync(IdentityConstants.ExternalScheme, context.Principal, pending);
        }

        context.Response.Redirect(Destination(client, context.Properties, error, signup));
        context.HandleResponse();
    }
}
