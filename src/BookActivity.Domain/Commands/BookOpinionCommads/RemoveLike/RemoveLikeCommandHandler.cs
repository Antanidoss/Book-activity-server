using BookActivity.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.BookOpinionCommads.RemoveLike;

internal sealed class RemoveLikeCommandHandler(IDbContext db) : IRequestHandler<RemoveLikeCommand, ValidationResult>
{
    public Task<ValidationResult> Handle(RemoveLikeCommand request, CancellationToken cancellationToken) =>
        BookOpinionReaction.ChangeAsync(db, request.BookId, request.UserIdOpinion, request.UserIdWhoLike,
            request.OpinionId, like: true, add: false, cancellationToken);
}
