using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Attributes;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using BookActivity.Application.Interfaces.Services;
using BookActivity.Application.Models.Dto.Create;
using BookActivity.Application.Models.Dto.Update;
using BookActivity.Shared.Constants;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers
{
    [Route(ApiConstants.BookService)]
    [Authorize(Roles = RoleNamesConstants.Admin)]
    public sealed class BookController : BaseController
    {
        private readonly IBookService _bookService;

        public BookController(IBookService bookService, [FromServices] CurrentUser currentUser = null) : base(currentUser)
        {
            _bookService = bookService;
        }

        [HttpPost(ApiConstants.AddActiveBookMethod)]
        [DtoValidator]
        public async Task<ActionResult> AddBookAsync([FromForm] CreateBookDto createBookModel)
        {
            return (await _bookService.AddActiveBookAsync(createBookModel)).ToActionResult();
        }

        [HttpDelete(ApiConstants.RemoveBookMethod)]
        public async Task<ActionResult> RemoveBookAsync(Guid bookId)
        {
            return (await _bookService.RemoveActiveBookAsync(bookId, _currentUser.Id)).ToActionResult();
        }

        [HttpPut(ApiConstants.UpdateBookMethod)]
        [DtoValidator]
        public async Task<ActionResult> UpdateBookAsync([FromBody] UpdateBookDto updateBookModel)
        {
            updateBookModel.UserId = _currentUser.Id;
            return (await _bookService.UpdateBookAsync(updateBookModel)).ToActionResult();
        }
    }
}
