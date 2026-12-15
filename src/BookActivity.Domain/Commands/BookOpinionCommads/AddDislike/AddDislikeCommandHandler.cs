using BookActivity.Domain.Interfaces;
using FluentValidation.Results;
using MediatR;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.BookOpinionCommads.AddDislike;

internal sealed class AddDislikeCommandHandler(IDbContext db) : IRequestHandler<AddDislikeCommand, ValidationResult>
{
    public Task<ValidationResult> Handle(AddDislikeCommand request, CancellationToken cancellationToken) =>
        BookOpinionReaction.ChangeAsync(db, request.BookId, request.UserIdOpinion, request.UserIdWhoDislike,
            request.OpinionId, like: false, add: true, cancellationToken);
}
