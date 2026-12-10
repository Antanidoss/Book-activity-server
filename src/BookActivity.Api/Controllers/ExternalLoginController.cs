using System.Security.Claims;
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
    public async Task<IActionResult> Providers() =>
        Ok((await schemes.GetAllSchemesAsync()).Where(s => s.HandlerType == typeof(PublicOAuthHandler)).Select(s => s.Name));

    [HttpPost("{provider}/login")]
    [EnableRateLimiting("account")]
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
    [EnableRateLimiting("account")]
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
