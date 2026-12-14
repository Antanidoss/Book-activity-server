using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderFiles;

public sealed record UpdatePaperPage(Guid ActiveBookId, Guid UserId, int CurrentPage) : IRequest<ReaderFileResult>;
