using BookActivity.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.BookOpinionCommads.RemoveDislike;

internal sealed class RemoveDislikeCommandHandler(IDbContext db) : IRequestHandler<RemoveDislikeCommand,
    ValidationResult>
{
    public Task<ValidationResult> Handle(RemoveDislikeCommand request, CancellationToken cancellationToken) =>
        BookOpinionReaction.ChangeAsync(db, request.BookId, request.UserIdOpinion, request.UserIdWhoDislike,
            like: false, add: false, cancellationToken);
}
