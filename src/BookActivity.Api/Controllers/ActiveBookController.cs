using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using BookActivity.Domain.Commands.ActiveBookCommands.RemoveActiveBook;
using BookActivity.Domain.Interfaces;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[Route(ApiConstants.ActiveBookService)]
[Authorize]
public sealed class ActiveBookController(IMediatorHandler mediator,
    CurrentUser currentUser) : BaseController(currentUser)
{
    [HttpPost(ApiConstants.AddActiveBookMethod)]
    public IActionResult AddActiveBookAsync() => StatusCode(410,
        "Add a book with a PDF, EPUB or FB2 file using /api/reader.");

    [HttpPut(ApiConstants.UpdateNumberPagesReadMethod)]
    public IActionResult UpdateNumberPagesReadAsync() => StatusCode(410, "Reading progress is updated by the reader.");

    [HttpDelete(ApiConstants.RemoveActiveBookMethod)]
    public async Task<ActionResult> RemoveActiveBookAsync([FromQuery] Guid activeBookId,
        CancellationToken cancellationToken = default) =>
        (await mediator.SendCommandAsync(new RemoveActiveBookCommand(activeBookId, _currentUser.Id),
            cancellationToken)).ToActionResult();
}
