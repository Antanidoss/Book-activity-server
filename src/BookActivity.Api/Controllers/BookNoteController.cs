using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Attributes;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using AutoMapper;
using BookActivity.Application.Models.Dto.Create;
using BookActivity.Domain.Commands.BookNoteCommands.AddBookNote;
using BookActivity.Domain.Commands.BookNoteCommands;
using BookActivity.Shared.Models;
using BookActivity.Domain.Interfaces;
using Microsoft.AspNetCore.Mvc;
using System.Linq;

namespace BookActivity.Api.Controllers
{
    [Route(ApiConstants.BookNoteService)]
    [Authorize]
    public sealed class BookNoteController : BaseController
    {
        private readonly IMediatorHandler _mediator;
        private readonly IMapper _mapper;

        public BookNoteController(IMediatorHandler mediator, IMapper mapper)
        {
            _mediator = mediator;
            _mapper = mapper;
        }

        [HttpDelete("{quoteId:guid}")]
        public async Task<ActionResult> DeleteQuote(Guid quoteId, [FromServices] CurrentUser user) =>
            (await _mediator.SendCommandAsync(new DeleteQuote(quoteId, user.Id))).ToActionResult();

        [HttpPost("{quoteId:guid}/like")]
        public async Task<ActionResult> AddLike(Guid quoteId, [FromServices] CurrentUser user) =>
            (await _mediator.SendCommandAsync(new ChangeQuoteLike(quoteId, user.Id, true))).ToActionResult();

        [HttpDelete("{quoteId:guid}/like")]
        public async Task<ActionResult> RemoveLike(Guid quoteId, [FromServices] CurrentUser user) =>
            (await _mediator.SendCommandAsync(new ChangeQuoteLike(quoteId, user.Id, false))).ToActionResult();

        [HttpPost(ApiConstants.AddBookNoteMethod)]
        [DtoValidator]
        public async Task<ActionResult> AddBookNote([FromBody] CreateBookNoteDto createBookNoteModel)
        {
            createBookNoteModel.Validate();
            var command = _mapper.Map<AddBookNoteCommand>(createBookNoteModel);
            var result = await _mediator.SendCommandAsync(command);
            if (result.Errors.Any(error => error.ErrorCode == AddBookNoteCommand.InvalidTextErrorCode.ToString()))
                return BadRequest(new
                {
                    errorCode = AddBookNoteCommand.InvalidTextErrorCode
                });
            if (result.Errors.Any(error => error.ErrorCode == AddBookNoteCommand.InvalidLocationErrorCode.ToString()))
                return BadRequest(new
                {
                    errorCode = AddBookNoteCommand.InvalidLocationErrorCode
                });

            return result.ToActionResult();
        }
    }
}
