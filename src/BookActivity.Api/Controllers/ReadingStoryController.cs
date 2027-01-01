using BookActivity.Api.Common.Constants;
using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Diary;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/diary/month")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReadingStoryController(ISender mediator) : ControllerBase
{
    [HttpPost("story")]
    [RequestSizeLimit(PrepareReadingStory.MaxBytes + 65536)]
    [EnableRateLimiting(ApiConstants.ReadingStoryRateLimit)]
    public async Task<IActionResult> PrepareStory(IFormFile image, CancellationToken ct)
    {
        var session = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (!LoginSession.IsTelegram(session.Properties))
        {
            return Forbid();
        }

        var request = new PrepareReadingStory(image);
        if (!(await new PrepareReadingStoryValidation().ValidateAsync(request, ct)).IsValid)
        {
            return BadRequest(new
            {
                errorCode = (int)PostError.ImageSize
            });
        }

        var (key, error) = await mediator.Send(request, ct);
        if (error != PostError.None)
        {
            var status = error == PostError.ImageProcessing
                ? StatusCodes.Status503ServiceUnavailable
                : StatusCodes.Status400BadRequest;
            return StatusCode(status, new
            {
                errorCode = (int)error
            });
        }

        return Ok(new
        {
            key
        });
    }

    [AllowAnonymous]
    [HttpGet("story.png")]
    public async Task<IActionResult> Story([FromQuery] Guid key, CancellationToken ct)
    {
        var image = await mediator.Send(new GetReadingStory(key), ct);
        if (image == null)
        {
            return NotFound();
        }

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        return File(image, "image/png");
    }
}
