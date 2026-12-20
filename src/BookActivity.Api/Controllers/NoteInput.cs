namespace BookActivity.Api.Controllers;

public sealed record NoteInput(string Text, Guid? FileVersion, string Position, Guid? Version = null);
