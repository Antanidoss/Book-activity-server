using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Attributes;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using AutoMapper;
using BookActivity.Application.Models.Dto.Create;
using BookActivity.Application.Models.Dto.Update;
using BookActivity.Domain.Commands.BookCommands.AddBook;
using BookActivity.Domain.Commands.BookCommands.RemoveBook;
using BookActivity.Domain.Commands.BookCommands.UpdateBook;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Domain.Queries;
using BookActivity.Domain.Validations;
using BookActivity.Shared.Constants;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace BookActivity.Api.Controllers
{
    [Route(ApiConstants.BookService)]
    [Authorize(Roles = RoleNamesConstants.Admin)]
    public sealed class BookController : BaseController
    {
        private readonly IMediatorHandler _mediator;
        private readonly IMapper _mapper;

        public BookController(IMediatorHandler mediator, IMapper mapper,
            [FromServices] CurrentUser currentUser = null) : base(currentUser)
        {
            _mediator = mediator;
            _mapper = mapper;
        }

        [AllowAnonymous]
        [HttpGet(BookCover.Route, Name = nameof(BookCover))]
        [HttpGet(BookCover.ThumbnailRoute, Name = nameof(BookCover.ThumbnailRoute))]
        public async Task<IActionResult> Cover(
            Guid id, [FromServices] ISender sender, CancellationToken ct, [FromRoute] string version = null)
        {
            var cover = await sender.Send(new GetBookCover(id, version), ct);
            if (cover == null)
            {
                Response.Headers.CacheControl = "no-store";
                return NotFound();
            }

            Response.Headers.XContentTypeOptions = "nosniff";
            Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
            Response.Headers.CacheControl = version != null || Request.Query["v"].ToString() == cover.Version
                ? "public, max-age=31536000, immutable"
                : "no-cache";

            var suffix = version == null ? "" : "-300";
            return File(cover.Data, cover.ContentType, lastModified: null,
                entityTag: new EntityTagHeaderValue($"\"{id:N}-{cover.Version}{suffix}\""));
        }

        [HttpPost(ApiConstants.AddActiveBookMethod)]
        [DtoValidator]
        public async Task<ActionResult> AddBookAsync([FromForm] CreateBookDto createBookModel)
        {
            createBookModel.Validate();
            return (await _mediator.SendCommandAsync(_mapper.Map<AddBookCommand>(createBookModel))).ToActionResult();
        }

        [HttpDelete(ApiConstants.RemoveBookMethod)]
        public async Task<ActionResult> RemoveBookAsync(Guid bookId)
        {
            CommonValidator.ThrowExceptionIfEmpty(bookId, nameof(bookId));
            return (await _mediator.SendCommandAsync(new RemoveBookCommand(bookId, _currentUser.Id))).ToActionResult();
        }

        [HttpPut(ApiConstants.UpdateBookMethod)]
        [DtoValidator]
        public async Task<ActionResult> UpdateBookAsync([FromBody] UpdateBookDto updateBookModel)
        {
            updateBookModel.UserId = _currentUser.Id;
            return (await _mediator.SendCommandAsync(_mapper.Map<UpdateBookCommand>(updateBookModel))).ToActionResult();
        }
    }
}
