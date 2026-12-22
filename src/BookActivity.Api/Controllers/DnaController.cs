using BookActivity.Domain.Dna;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/dna")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DnaController(ISender sender, CurrentUser user) : ControllerBase
{
    private const string BookRoute = "books/{bookId:guid}";

    [HttpGet]
    public Task<ReaderDna> Profile(CancellationToken ct) => sender.Send(new GetReaderDna(user.Id), ct);

    [HttpGet(BookRoute)]
    public async Task<IActionResult> Book(Guid bookId, [FromQuery] bool adaptive, CancellationToken ct)
    {
        var result = await sender.Send(new GetBookDna(user.Id, bookId, adaptive), ct);
        if (result == null)
        {
            return NotFound();
        }

        // Older tabs can only render fiction labels, including the shared traits in a match.
        return Ok(!adaptive && result.Groups.Any(group => group != DnaTrait.Fiction)
            ? result with
            {
                Traits = [],
                SharedTraits = [],
                Match = null
            }
            : result);
    }

    [HttpPut(BookRoute + "/feedback")]
    public async Task<IActionResult> Feedback(Guid bookId, [FromBody] DnaFeedback input,
        [FromHeader(Name = "X-Expected-User-Id")] Guid expectedUserId, CancellationToken ct)
    {
        if (expectedUserId != user.Id)
        {
            return Forbid();
        }

        var result = await sender.Send(new SaveDnaFeedback(user.Id, bookId, input), ct);
        return result.IsValid ? NoContent() : BadRequest(new
        {
            errorCode = StatusCodes.Status400BadRequest
        });
    }
}
