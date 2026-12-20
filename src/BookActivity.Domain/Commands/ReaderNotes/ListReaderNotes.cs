using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderNotes;

public sealed record ListReaderNotes(Guid ActiveBookId, Guid UserId) : IRequest<ReaderNoteResult>;
