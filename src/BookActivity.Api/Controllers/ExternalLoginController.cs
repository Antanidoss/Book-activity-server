using System.Security.Claims;
using BookActivity.Api.Common.Constants;
using BookActivity.Domain.Queries.AppUserQueries;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BookActivity.Api.Controllers;

[Route("user/external")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ExternalLoginController(IAuthenticationSchemeProvider schemes) : ControllerBase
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
            .Where(scheme => scheme.HandlerType == typeof(PublicOAuthHandler))
            .Select(scheme => scheme.Name)
            .ToArray();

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

    private async Task<IActionResult> Start(string provider, AuthenticationProperties properties)
    {
        var scheme = await schemes.GetSchemeAsync(provider);
        return scheme?.HandlerType == typeof(PublicOAuthHandler) ? Challenge(properties, scheme.Name) : NotFound();
    }
}
