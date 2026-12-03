using BookActivity.Domain.Commands.ReaderPosition;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/reader/{activeBookId:guid}/position")]
public sealed class ReaderPositionController(ISender mediator, CurrentUser user) : ControllerBase
{
    public sealed record PositionUpdate(Guid FileVersion, Guid PositionVersion, string Position, double Fraction, int? Page = null);

    [HttpGet]
    public async Task<IActionResult> Get(Guid activeBookId, CancellationToken ct)
    {
        var result = await mediator.Send(new GetReaderPosition(activeBookId, user.Id), ct);
        return result.Status == ReaderPositionStatus.NotFound ? NotFound() : Ok(result.Data);
    }

    [HttpPut]
    public async Task<IActionResult> Put(Guid activeBookId, PositionUpdate update, CancellationToken ct)
    {
        var input = update == null ? null : new ReaderPositionInput(update.FileVersion, update.PositionVersion, update.Position, update.Fraction, update.Page);
        var result = await mediator.Send(new UpdateReaderPosition(activeBookId, user.Id, input), ct);
        return result.Status switch
        {
            ReaderPositionStatus.Ok => Ok(new { result.PositionVersion }),
            ReaderPositionStatus.Invalid => BadRequest(),
            ReaderPositionStatus.NotFound => NotFound(),
            ReaderPositionStatus.Conflict => Conflict(),
            _ => throw new InvalidOperationException("Unexpected reader position result.")
        };
    }
}
