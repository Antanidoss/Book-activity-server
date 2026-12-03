using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Attributes;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using AutoMapper;
using BookActivity.Application.Models.Dto.Create;
using BookActivity.Domain.Commands.BookNoteCommands.AddBookNote;
using BookActivity.Domain.Interfaces;
using Microsoft.AspNetCore.Mvc;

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

        [HttpPost(ApiConstants.AddBookNoteMethod)]
        [DtoValidator]
        public async Task<ActionResult> AddBookNote([FromBody] CreateBookNoteDto createBookNoteModel)
        {
            createBookNoteModel.Validate();
            var command = _mapper.Map<AddBookNoteCommand>(createBookNoteModel);
            return (await _mediator.SendCommandAsync(command)).ToActionResult();
        }
    }
}
