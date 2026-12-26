using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Attributes;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Commands.BookOpinionCommads;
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
        private const string OpinionRoute = "{id:guid}";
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
                Grade = addBookOpinionDto.Grade.GetValueOrDefault(),
                Descriptions = addBookOpinionDto.Description,
                UserId = addBookOpinionDto.UserId
            };
            return (await _mediator.SendCommandAsync(command)).ToActionResult();
        }

        [HttpPut(OpinionRoute)]
        public async Task<ActionResult> EditAsync(
            Guid id, [FromBody] EditBookOpinionDto dto, CancellationToken cancellationToken)
        {
            var command = new EditBookOpinion(id, _currentUser.Id, dto?.Grade, dto?.Description);

            return (await _mediator.SendCommandAsync(command, cancellationToken)).ToActionResult();
        }

        [HttpDelete(OpinionRoute)]
        public async Task<ActionResult> DeleteAsync(Guid id, CancellationToken cancellationToken)
        {
            var command = new DeleteBookOpinion(id, _currentUser.Id);

            return (await _mediator.SendCommandAsync(command, cancellationToken)).ToActionResult();
        }

        [HttpPost(ApiConstants.AddBookOpinionDislikeMethod)]
        public async Task<ActionResult> AddDislikeAsync(
            Guid bookId, Guid userIdOpinion, Guid? opinionId)
        {
            var command = new AddDislikeCommand(_currentUser.Id, bookId, userIdOpinion) { OpinionId = opinionId };

            return (await _mediator.SendCommandAsync(command)).ToActionResult();
        }

        [HttpPost(ApiConstants.AddBookOpinionLikeMethod)]
        public async Task<ActionResult> AddLikeAsync(
            Guid bookId, Guid userIdOpinion, Guid? opinionId)
        {
            var command = new AddLikeCommand(_currentUser.Id, bookId, userIdOpinion) { OpinionId = opinionId };

            return (await _mediator.SendCommandAsync(command)).ToActionResult();
        }

        [HttpDelete(ApiConstants.RemoveBookOpinionDislikeMethod)]
        public async Task<ActionResult> RemoveDislikeAsync(
            Guid bookId, Guid userIdOpinion, Guid? opinionId)
        {
            var command = new RemoveDislikeCommand(_currentUser.Id, bookId, userIdOpinion) { OpinionId = opinionId };

            return (await _mediator.SendCommandAsync(command)).ToActionResult();
        }

        [HttpDelete(ApiConstants.RemoveBookOpinionLikeMethod)]
        public async Task<ActionResult> RemoveLikeAsync(
            Guid bookId, Guid userIdOpinion, Guid? opinionId)
        {
            var command = new RemoveLikeCommand(_currentUser.Id, bookId, userIdOpinion) { OpinionId = opinionId };

            return (await _mediator.SendCommandAsync(command)).ToActionResult();
        }
    }
}
