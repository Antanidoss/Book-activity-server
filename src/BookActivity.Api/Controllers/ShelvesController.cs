using BookActivity.Domain.Commands.Shelves;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("shelves")]
public sealed class ShelvesController(ISender sender, CurrentUser user) : ControllerBase
{
    private const string ItemRoute = "{shelfId:guid}/books/{bookId:guid}";

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] Guid? bookId, CancellationToken ct) =>
        Ok(await sender.Send(new ListShelves(user.Id, bookId), ct));

    [HttpGet("{shelfId:guid}/books")]
    public async Task<IActionResult> Books(Guid shelfId, [FromQuery] int skip, CancellationToken ct)
    {
        if (skip < 0)
            return BadRequest();

        var books = await sender.Send(new ListShelfBooks(user.Id, shelfId, skip), ct);
        return books == null ? NotFound() : Ok(books);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateShelfInput input, CancellationToken ct) =>
        Result(await sender.Send(new CreateShelf(user.Id, input.Name, input.BookId), ct));

    [HttpDelete("{shelfId:guid}")]
    public async Task<IActionResult> Delete(Guid shelfId, CancellationToken ct) =>
        Result(await sender.Send(new DeleteShelf(user.Id, shelfId), ct));

    [HttpPut(ItemRoute)]
    public async Task<IActionResult> AddBook(Guid shelfId, Guid bookId, CancellationToken ct) =>
        Result(await sender.Send(new SetShelfBook(user.Id, shelfId, bookId, true), ct));

    [HttpDelete(ItemRoute)]
    public async Task<IActionResult> RemoveBook(Guid shelfId, Guid bookId, CancellationToken ct) =>
        Result(await sender.Send(new SetShelfBook(user.Id, shelfId, bookId, false), ct));

    private IActionResult Result(ShelfStatus status) => status switch
    {
        ShelfStatus.Ok => NoContent(),
        ShelfStatus.InvalidName => BadRequest(new { errorCode = (int)ApiErrorCode.InvalidShelfName }),
        ShelfStatus.MissingShelf => NotFound(new { errorCode = (int)ApiErrorCode.MissingShelf }),
        ShelfStatus.MissingBook => NotFound(new { errorCode = (int)ApiErrorCode.RequestedBookMissing }),
        _ => throw new InvalidOperationException()
    };
}
