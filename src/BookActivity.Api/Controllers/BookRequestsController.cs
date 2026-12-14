using AutoMapper;
using BookActivity.Application.Models.Dto.Create;
using BookActivity.Domain.Commands.BookCommands.AddBook;
using BookActivity.Domain.Commands.BookRequests;
using BookActivity.Shared.Constants;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[Route("book-requests")]
[Authorize]
public sealed class BookRequestsController(ISender sender, IMapper mapper, CurrentUser currentUser) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Submit([FromBody] SubmitBookRequestInput input, CancellationToken ct)
    {
        if (input == null || !ModelState.IsValid ||
            !await sender.Send(new SubmitBookRequest(currentUser.Id, input.Title, input.Author, input.Isbn), ct))
            return BadRequest(new
            {
                errorCode = (int)ApiErrorCode.InvalidBookRequest
            });

        return NoContent();
    }

    [HttpGet]
    [Authorize(Roles = RoleNamesConstants.Admin)]
    public async Task<IActionResult> Pending([FromQuery] int skip, CancellationToken ct)
    {
        if (skip < 0 || !ModelState.IsValid)
            return BadRequest();

        var requests = await sender.Send(new PendingBookRequests(skip), ct);
        return Ok(new
        {
            items = requests.Take(PendingBookRequests.PageSize),
            hasMore = requests.Length > PendingBookRequests.PageSize
        });
    }

    [HttpPost("{id:guid}/create")]
    [Authorize(Roles = RoleNamesConstants.Admin)]
    public async Task<IActionResult> Create(Guid id, [FromForm] CreateBookDto input, CancellationToken ct)
    {
        if (input?.Image == null || !ModelState.IsValid)
            return BadRequest(new
            {
                errorCode = (int)ApiErrorCode.InvalidRequestedBook
            });

        return ResolutionResult(await sender.Send(new ResolveBookRequest(id, null, mapper.Map<AddBookCommand>(input)), ct));
    }

    [HttpPost("{id:guid}/existing/{bookId:guid}")]
    [Authorize(Roles = RoleNamesConstants.Admin)]
    public async Task<IActionResult> UseExisting(Guid id, Guid bookId, CancellationToken ct) =>
        ResolutionResult(await sender.Send(new ResolveBookRequest(id, bookId, null), ct));

    private IActionResult ResolutionResult(ApiErrorCode? error)
    {
        if (!error.HasValue)
            return NoContent();

        var body = new
        {
            errorCode = (int)error.Value
        };
        return error is ApiErrorCode.BookRequestClosed or ApiErrorCode.RequestedTitleAlreadyExists
            ? Conflict(body)
            : BadRequest(body);
    }
}
