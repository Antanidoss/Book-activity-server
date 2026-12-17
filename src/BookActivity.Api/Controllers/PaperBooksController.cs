using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/reader/paper")]
public sealed class PaperBooksController(ISender mediator, CurrentUser currentUser) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create(
        CreatePaperBookInput input, CancellationToken ct, [FromQuery] Guid[] shelfIds = null)
    {
        var result = await mediator.Send(new CreatePaperBook(input.BookId, currentUser.Id, input.TotalPages,
            input.CurrentPage, shelfIds), ct);
        return result.Status == ReaderFileStatus.Ok ? Ok(new
        {
            result.ActiveBookId
        }) : Error(result.Status);
    }

    [HttpPut("{activeBookId:guid}/page")]
    public async Task<IActionResult> Update(
        Guid activeBookId,
        [FromBody] int currentPage,
        CancellationToken ct,
        [FromQuery] DateTimeOffset? expectedUpdate = null)
    {
        var result = await mediator.Send(
            new UpdatePaperPage(activeBookId, currentUser.Id, currentPage, expectedUpdate), ct);
        return result.Status == ReaderFileStatus.Ok ? NoContent() : Error(result.Status);
    }

    private IActionResult Error(ReaderFileStatus status) => status switch
    {
        ReaderFileStatus.Invalid => BadRequest(new { errorCode = (int)ApiErrorCode.InvalidPaperPages }),
        ReaderFileStatus.Conflict => Conflict(new { errorCode = (int)ApiErrorCode.PaperBookConflict }),
        ReaderFileStatus.NotFound => NotFound(new { errorCode = (int)ApiErrorCode.PaperBookNotFound }),
        ReaderFileStatus.MissingShelf => NotFound(new { errorCode = (int)ApiErrorCode.MissingShelf }),
        _ => throw new InvalidOperationException("Unexpected paper book result.")
    };
}
