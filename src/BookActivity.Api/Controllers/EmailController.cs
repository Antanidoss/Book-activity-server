using System.Security.Claims;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using BookActivity.Domain.Commands.AppUserCommands;
using BookActivity.Domain.Commands.AppUserCommands.EmailVerification;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BookActivity.Api.Controllers;

[Route("user/email")]
[EnableRateLimiting(ApiConstants.EmailRateLimit)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(16 * 1024)]
public sealed class EmailController(ISender sender, IConfiguration configuration) : ControllerBase
{
    [HttpPost("registration")]
    public Task<IActionResult> Registration([FromBody] EmailInput input, CancellationToken ct) =>
        Execute(new RequestEmailCode(input?.Email), ct);

    [Authorize]
    [HttpPost("change")]
    public async Task<IActionResult> Change([FromBody] EmailInput input, CancellationToken ct)
    {
        var session = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        return await Execute(new RequestEmailCode(input?.Email, UserId(), input?.Password,
            LoginSession.SignedInAt(session.Properties)), ct);
    }

    [Authorize]
    [HttpPost("confirm")]
    public Task<IActionResult> Confirm([FromBody] EmailInput input, CancellationToken ct) =>
        Execute(new ConfirmEmailChange(UserId(), input?.Email, input?.Code), ct);

    [HttpPost("yandex")]
    public async Task<IActionResult> Yandex([FromBody] EmailInput input, CancellationToken ct)
    {
        var pending = await HttpContext.AuthenticateAsync(IdentityConstants.ExternalScheme);
        var key = pending.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        var email = pending.Principal?.FindFirstValue(ClaimTypes.Email);
        if (User.Identity?.IsAuthenticated == true || key == null || email == null || input == null ||
            pending.Properties?.Items.ContainsKey(ExternalAuthentication.PendingYandex) != true)
        {
            return BadRequest(new
            {
                errorCode = (int)ApiErrorCode.ExternalLoginFailed
            });
        }

        if (input.Code == null)
        {
            return await Execute(new RequestEmailCode(email, yandexKey: key), ct);
        }

        var result = await sender.Send(new ExternalLogin("Yandex", key, email, null,
            pending.Properties.Items.ContainsKey(ExternalAuthentication.Remember),
            !string.IsNullOrWhiteSpace(configuration["AdminAddress"]), input.Code), ct);
        if (result.HasValue)
        {
            return BadRequest(new
            {
                errorCode = (int)result.Value
            });
        }

        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
        return NoContent();
    }

    private Guid UserId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier));

    private async Task<IActionResult> Execute(BookActivity.Domain.Commands.Command command, CancellationToken ct)
    {
        var result = await sender.Send(command, ct);
        return result.IsValid ? NoContent() : result.ToActionResult();
    }
}
