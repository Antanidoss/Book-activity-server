using System.Collections.Generic;

namespace BookActivity.Domain.Commands.ReaderNotes;

public sealed record ReaderNoteResult(ReaderNoteStatus Status, ReaderNoteData Note = null,
    IReadOnlyList<ReaderNoteData> Notes = null);
