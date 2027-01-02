using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderFiles;

public sealed record CreatePublicBook(Guid BookId, Guid UserId, Guid[] ShelfIds = null)
    : IRequest<ReaderFileResult>;
