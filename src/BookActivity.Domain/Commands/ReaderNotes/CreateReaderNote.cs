using System;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderNotes;

public sealed record CreateReaderNote(Guid ActiveBookId, Guid UserId,
    ReaderNoteInput Input) : IRequest<ReaderNoteResult>;
