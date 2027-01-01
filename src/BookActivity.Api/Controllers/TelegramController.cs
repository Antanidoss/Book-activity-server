using System.Security.Claims;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.Middleware;
using BookActivity.Domain.Commands.AppUserCommands;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BookActivity.Api.Controllers;

[Route("user/telegram")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(32 * 1024)]
public sealed class TelegramController(ISender mediator, IConfiguration configuration) : ControllerBase
{
    public sealed record Launch(string InitData, Guid? UserId = null, bool CreateAccount = false);
    public sealed record Preferences(bool? Notifications, bool? Reminders, bool? Weekly);

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting(ApiConstants.AccountRateLimit)]
    public async Task<IActionResult> Login([FromBody] Launch input, CancellationToken ct)
    {
        if (!FromReaderApp())
        {
            return Forbid();
        }

        var command = new TelegramLogin(input?.InitData, CreateAccount: input?.CreateAccount == true);
        var result = await mediator.Send(command, ct);
        return result.Error.HasValue ? ResponseFor(result.Error) : Ok(new
        {
            result.Linked,
            result.Telegram,
            result.BrowserRequest
        });
    }

    [AllowAnonymous]
    [HttpPost("register")]
    [EnableRateLimiting(ApiConstants.AccountRateLimit)]
    public async Task<IActionResult> Register([FromBody] TelegramRegistration input, CancellationToken ct)
    {
        if (!FromReaderApp())
        {
            return Forbid();
        }

        var pending = await HttpContext.AuthenticateAsync(IdentityConstants.ExternalScheme);
        var key = pending.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (User.Identity?.IsAuthenticated == true || key == null || string.IsNullOrEmpty(input?.Nonce) ||
            !pending.Properties.Items.TryGetValue(ExternalAuthentication.TelegramSignup, out var nonce) ||
            input.Nonce != nonce)
        {
            return ResponseFor(ApiErrorCode.ExternalLoginFailed);
        }

        var command = new ExternalLogin(ExternalAuthentication.Telegram, key, null, null,
            pending.Properties.Items.ContainsKey(ExternalAuthentication.Remember), CreateTelegramAccount: true);
        var error = await mediator.Send(command, ct);
        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        return ResponseFor(error);
    }

    public sealed record BrowserInput(string Nonce, bool Confirm);

    [AllowAnonymous]
    [HttpPost("browser")]
    [EnableRateLimiting(ApiConstants.AccountRateLimit)]
    public async Task<IActionResult> Browser([FromBody] BrowserInput input, CancellationToken ct)
    {
        if (!FromReaderApp())
        {
            return Forbid();
        }

        var result = await mediator.Send(new ConfirmTelegramBrowser(input?.Nonce, input?.Confirm == true), ct);
        return result.Error.HasValue || input.Confirm ? ResponseFor(result.Error) : Ok(new
        {
            result.UserName,
            result.Telegram,
            result.Start
        });
    }

    [HttpPost("link")]
    [EnableRateLimiting(ApiConstants.AccountRateLimit)]
    public async Task<IActionResult> Link([FromBody] Launch input, CancellationToken ct)
    {
        if (!FromReaderApp())
        {
            return Forbid();
        }

        var session = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        var result = await mediator.Send(new TelegramLogin(input?.InitData, UserId(),
            LoginSession.SignedInAt(session.Properties), input?.UserId), ct);
        return ResponseFor(result.Error);
    }

    [HttpGet("settings")]
    public async Task<IActionResult> Settings(CancellationToken ct) =>
        Ok(await mediator.Send(new GetTelegramSettings(UserId()), ct));

    [HttpPut("settings")]
    public async Task<IActionResult> Save([FromBody] Preferences input, CancellationToken ct)
    {
        if (input is not { Notifications: bool notifications, Reminders: bool reminders, Weekly: bool weekly })
        {
            return BadRequest();
        }

        return ResponseFor(await mediator.Send(new SaveTelegramSettings(UserId(), notifications, reminders, weekly), ct));
    }

    [HttpPost("unlink")]
    public async Task<IActionResult> Unlink(CancellationToken ct) =>
        ResponseFor(await mediator.Send(new UnlinkLogin(UserId(), "Telegram"), ct));

    private bool FromReaderApp() => string.Equals(Request.Headers.Origin, TrustedOriginMiddleware.GetOrigin(configuration),
        StringComparison.OrdinalIgnoreCase);

    private Guid UserId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private IActionResult ResponseFor(ApiErrorCode? error) =>
        error.HasValue ? BadRequest(new
        {
            errorCode = (int)error.Value
        }) : NoContent();
}
