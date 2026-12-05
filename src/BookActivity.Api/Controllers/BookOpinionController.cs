using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Attributes;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Commands.BookOpinionCommads.AddBookOpinion;
using BookActivity.Domain.Commands.BookOpinionCommads.AddDislike;
using BookActivity.Domain.Commands.BookOpinionCommads.AddLike;
using BookActivity.Domain.Commands.BookOpinionCommads.RemoveDislike;
using BookActivity.Domain.Commands.BookOpinionCommads.RemoveLike;
using BookActivity.Application.Models.Dto.Update;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers
{
    [Route(ApiConstants.BookRatingService)]
    [Authorize]
    public class BookOpinionController : BaseController
    {
        private readonly IMediatorHandler _mediator;

        public BookOpinionController(IMediatorHandler mediator, CurrentUser currentUser) : base(currentUser)
        {
            _mediator = mediator;
        }

        [HttpPost(ApiConstants.AddBookOpinionMethod)]
        [DtoValidator]
        public async Task<ActionResult> AddBookOpinionAsync([FromBody] AddBookOpinionDto addBookOpinionDto)
        {
            addBookOpinionDto.UserId = _currentUser.Id;

            var command = new AddBookOpinionCommand
            {
                BookId = addBookOpinionDto.BookId,
                Grade = addBookOpinionDto.Grade,
                Descriptions = addBookOpinionDto.Description,
                UserId = addBookOpinionDto.UserId
            };
            return (await _mediator.SendCommandAsync(command)).ToActionResult();
        }

        [HttpPost(ApiConstants.AddBookOpinionDislikeMethod)]
        public async Task<ActionResult> AddDislikeAsync(
            Guid bookId, Guid userIdOpinion, [FromServices] CurrentUser currentUser)
        {
            return (await _mediator.SendCommandAsync(
                new AddDislikeCommand(currentUser.Id, bookId, userIdOpinion))).ToActionResult();
        }

        [HttpPost(ApiConstants.AddBookOpinionLikeMethod)]
        public async Task<ActionResult> AddLikeAsync(
            Guid bookId, Guid userIdOpinion, [FromServices] CurrentUser currentUser)
        {
            return (await _mediator.SendCommandAsync(
                new AddLikeCommand(currentUser.Id, bookId, userIdOpinion))).ToActionResult();
        }

        [HttpDelete(ApiConstants.RemoveBookOpinionDislikeMethod)]
        public async Task<ActionResult> RemoveDislikeAsync(
            Guid bookId, Guid userIdOpinion, [FromServices] CurrentUser currentUser)
        {
            return (await _mediator.SendCommandAsync(
                new RemoveDislikeCommand(currentUser.Id, bookId, userIdOpinion))).ToActionResult();
        }

        [HttpDelete(ApiConstants.RemoveBookOpinionLikeMethod)]
        public async Task<ActionResult> RemoveLikeAsync(
            Guid bookId, Guid userIdOpinion, [FromServices] CurrentUser currentUser)
        {
            return (await _mediator.SendCommandAsync(
                new RemoveLikeCommand(currentUser.Id, bookId, userIdOpinion))).ToActionResult();
        }
    }
}
