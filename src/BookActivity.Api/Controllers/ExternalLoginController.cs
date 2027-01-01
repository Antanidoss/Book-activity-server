using System.Security.Claims;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.Middleware;
using BookActivity.Domain.Commands.AppUserCommands;
using BookActivity.Domain.Queries.AppUserQueries;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BookActivity.Api.Controllers;

[Route("user/external")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ExternalLoginController(IAuthenticationSchemeProvider schemes, IConfiguration configuration)
    : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Providers() => Ok(await GetEnabledProvidersAsync());

    [Authorize]
    [HttpGet("linkable")]
    public async Task<IActionResult> LinkableProviders([FromServices] ISender mediator, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return Unauthorized();
        }

        var query = new GetLinkableProvidersQuery(userId, await GetEnabledProvidersAsync());
        return Ok(await mediator.Send(query, cancellationToken));
    }

    private async Task<string[]> GetEnabledProvidersAsync() =>
        (await schemes.GetAllSchemesAsync())
            .Where(scheme => scheme.HandlerType == typeof(PublicOAuthHandler) ||
                scheme.Name == ExternalAuthentication.Telegram)
            .Select(scheme => scheme.Name)
            .ToArray();

    [HttpPost("{provider}/telegram")]
    [EnableRateLimiting(ApiConstants.AccountRateLimit)]
    public Task<IActionResult> Telegram(string provider, [FromForm] string request)
    {
        if (!FromReaderApp())
        {
            return Task.FromResult<IActionResult>(Forbid());
        }

        if (string.IsNullOrWhiteSpace(request) || request.Length > 2048)
        {
            return Task.FromResult<IActionResult>(BadRequest());
        }

        var properties = new AuthenticationProperties();
        properties.Items[ExternalAuthentication.TelegramRequest] = request;
        return Start(provider, properties);
    }

    [HttpPost("{provider}/login")]
    [EnableRateLimiting(ApiConstants.AccountRateLimit)]
    public Task<IActionResult> Login(string provider, [FromForm] bool rememberMe, [FromForm] string returnTo)
    {
        var properties = new AuthenticationProperties();
        if (User.Identity?.IsAuthenticated == true)
            return Task.FromResult<IActionResult>(Conflict());

        if (rememberMe)
            properties.Items[ExternalAuthentication.Remember] = "true";
        if (Url.IsLocalUrl(returnTo) && returnTo.StartsWith('/'))
            properties.Items[ExternalAuthentication.ReturnTo] = returnTo;
        return Start(provider, properties);
    }

    [Authorize]
    [HttpPost("{provider}/unlink")]
    public async Task<IActionResult> Unlink(string provider, [FromServices] ISender mediator, CancellationToken ct)
    {
        if (provider is not ("Google" or "Yandex"))
        {
            return NotFound();
        }

        var id = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var error = await mediator.Send(new UnlinkLogin(id, provider), ct);
        return error.HasValue ? BadRequest(new
        {
            errorCode = (int)error.Value
        }) : NoContent();
    }

    [Authorize]
    [HttpPost("{provider}/link")]
    [EnableRateLimiting(ApiConstants.AccountRateLimit)]
    public Task<IActionResult> Link(string provider)
    {
        var properties = new AuthenticationProperties();
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            return Task.FromResult<IActionResult>(Unauthorized());

        properties.Items[ExternalAuthentication.LinkUserId] = id.ToString();
        return Start(provider, properties);
    }

    private bool FromReaderApp() => string.Equals(Request.Headers.Origin,
        TrustedOriginMiddleware.GetOrigin(configuration), StringComparison.OrdinalIgnoreCase);

    private async Task<IActionResult> Start(string provider, AuthenticationProperties properties)
    {
        var scheme = await schemes.GetSchemeAsync(provider);
        if (scheme?.Name == ExternalAuthentication.Telegram)
        {
            if (properties.Items.ContainsKey(ExternalAuthentication.TelegramRequest))
            {
                return NotFound();
            }

            if (!FromReaderApp())
            {
                return Forbid();
            }

            // The SPA starts sign-in with a credentialed POST, then navigates in the same tab.
            await HttpContext.ChallengeAsync(scheme.Name, properties);
            var url = Response.Headers.Location.ToString();
            Response.Headers.Remove("Location");
            return Ok(new
            {
                url
            });
        }

        return scheme?.HandlerType == typeof(PublicOAuthHandler) ? Challenge(properties, scheme.Name) : NotFound();
    }
}
