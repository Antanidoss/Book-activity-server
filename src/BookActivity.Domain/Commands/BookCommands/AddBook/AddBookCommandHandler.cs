using BookActivity.Domain.Events.BookEvents;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using MediatR;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.BookCommands.AddBook
{
    internal sealed class AddBookCommandHandler : CommandHandler,
        IRequestHandler<AddBookCommand, ValidationResult>
    {
        private readonly IDbContext _efContext;

        public AddBookCommandHandler(IDbContext efContext)
        {
            _efContext = efContext;
        }

        public async Task<ValidationResult> Handle(AddBookCommand request, CancellationToken cancellationToken)
        {
            if (!request.IsValid())
                return request.ValidationResult;

            var authorIds = request.AuthorIds.Distinct().ToArray();
            var bookAuthors = authorIds.Select(a => new BookAuthor(a));
            var bookCategories = request.CategoryIds.Distinct().Select(c => new BookCategory(c)).ToArray();
            Book newBook = new(request.Title, request.Description, request.ImageData, bookAuthors, bookCategories);

            newBook.Isbn = string.IsNullOrWhiteSpace(request.Isbn) ? null : request.Isbn.Trim();

            newBook.AddDomainEvent(new AddBookEvent(newBook.Id, newBook.Title, newBook.Description, authorIds));
            await _efContext.Books.AddAsync(newBook, cancellationToken);

            return await Commit(_efContext, cancellationToken);
        }
    }
}
