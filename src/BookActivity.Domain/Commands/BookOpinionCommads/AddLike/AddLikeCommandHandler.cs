using BookActivity.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.BookOpinionCommads.AddLike;

internal sealed class AddLikeCommandHandler(IDbContext db) : IRequestHandler<AddLikeCommand, ValidationResult>
{
    public Task<ValidationResult> Handle(AddLikeCommand request, CancellationToken cancellationToken) =>
        BookOpinionReaction.ChangeAsync(db, request.BookId, request.UserIdOpinion, request.UserIdWhoLike,
            request.OpinionId, like: true, add: true, cancellationToken);
}
