using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Attributes;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using BookActivity.Api.Common.Models;
using BookActivity.Application.Extensions;
using BookActivity.Application.Models.Dto.Create;
using BookActivity.Application.Models.Dto.Update;
using BookActivity.Domain.Commands.ActiveBookCommands;
using BookActivity.Domain.Commands.ActiveBookCommands.AddActiveBook;
using BookActivity.Domain.Commands.ActiveBookCommands.RemoveActiveBook;
using BookActivity.Domain.Interfaces;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[Route(ApiConstants.ActiveBookService)]
[Authorize]
public sealed class ActiveBookController(IMediatorHandler mediator, CurrentUser currentUser) : BaseController(currentUser)
{
    [HttpPost(ApiConstants.AddActiveBookMethod)]
    [DtoValidator]
    public async Task<ApiResult<Guid>> AddActiveBookAsync([FromBody] CreateActiveBookDto dto, CancellationToken cancellationToken = default)
    {
        var command = new AddActiveBookCommand
        {
            BookId = dto.BookId, TotalNumberPages = dto.TotalNumberPages,
            NumberPagesRead = dto.NumberPagesRead, UserId = _currentUser.Id
        };
        var result = await mediator.SendCommandAsync(command, cancellationToken);
        return result.ToResult(command.Id).ToApiResult();
    }

    [HttpPut(ApiConstants.UpdateNumberPagesReadMethod)]
    [DtoValidator]
    public async Task<ActionResult> UpdateNumberPagesReadAsync([FromBody] UpdateNumberPagesReadDto dto, CancellationToken cancellationToken = default) =>
        (await mediator.SendCommandAsync(new UpdateActiveBookCommand
        {
            Id = dto.ActiveBookId, NumberPagesRead = dto.NumberPagesRead, UserId = _currentUser.Id
        }, cancellationToken)).ToActionResult();

    [HttpDelete(ApiConstants.RemoveActiveBookMethod)]
    public async Task<ActionResult> RemoveActiveBookAsync([FromQuery] Guid activeBookId, CancellationToken cancellationToken = default) =>
        (await mediator.SendCommandAsync(new RemoveActiveBookCommand(activeBookId, _currentUser.Id), cancellationToken)).ToActionResult();
}
