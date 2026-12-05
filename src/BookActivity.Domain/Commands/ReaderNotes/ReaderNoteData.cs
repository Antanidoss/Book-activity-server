using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderNotes;

public sealed record ReaderNoteData(Guid Id, string Text, Guid? FileVersion, string Position, DateTime UpdatedAt,
    Guid Version);
