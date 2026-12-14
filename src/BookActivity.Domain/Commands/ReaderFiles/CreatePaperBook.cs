using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderFiles;

public sealed record CreatePaperBook(Guid BookId, Guid UserId, int TotalPages, int CurrentPage) : IRequest<ReaderFileResult>;
