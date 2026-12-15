using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using BookActivity.Api.PasswordRecovery;
using BookActivity.Domain.Commands.AppUserCommands.PasswordRecovery;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BookActivity.Api.Controllers;

[Route(ApiConstants.AppUserService + "/password")]
[EnableRateLimiting(ApiConstants.AccountRateLimit)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(32 * 1024)]
public sealed class PasswordRecoveryController : ControllerBase
{
    [HttpPost("forgot")]
    public async Task<IActionResult> Forgot([FromBody] ForgotPasswordInput input,
        [FromServices] PasswordRecoveryMail mail, CancellationToken cancellationToken)
    {
        if (input == null || !ModelState.IsValid ||
            !(await new ForgotPasswordInputValidator().ValidateAsync(input, cancellationToken)).IsValid)
        {
            return BadRequest(new
            {
                errorCode = (int)ApiErrorCode.InvalidRecoveryEmail
            });
        }

        return mail.TryEnqueue(input.Email) ? NoContent() : StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    [HttpPost("reset")]
    public async Task<IActionResult> Reset([FromBody] ResetPasswordInput input,
        [FromServices] ISender mediator, CancellationToken cancellationToken)
    {
        if (input == null || !ModelState.IsValid)
        {
            return BadRequest(new
            {
                errorCode = (int)ApiErrorCode.InvalidPasswordResetLink
            });
        }

        var result = await mediator.Send(new ResetReaderPassword(input.UserId, input.Token, input.Password),
            cancellationToken);
        return result.IsValid ? NoContent() : result.ToActionResult();
    }
}
