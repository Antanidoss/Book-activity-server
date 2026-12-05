using System;
using System.Collections.Generic;
using MediatR;

namespace BookActivity.Domain.Commands.ReaderNotes;

public enum ReaderNoteStatus
{
    Ok, NotFound, Invalid, Conflict, InvalidContent
}
