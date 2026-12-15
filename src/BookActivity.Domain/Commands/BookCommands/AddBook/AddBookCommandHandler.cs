using BookActivity.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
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

            await _efContext.Books.AddAsync(request.CreateBook(), cancellationToken);

            return await Commit(_efContext, cancellationToken);
        }
    }
}
