using System;

namespace BookActivity.Domain.Commands.ReaderNotes;

public sealed record ReaderNoteInput(string Text, Guid? FileVersion, string Position, Guid? Version);
