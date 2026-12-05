using System;

namespace BookActivity.Domain.Commands.BookNoteCommands.AddBookNote
{
    public class AddBookNoteCommand : BookNoteCommand
    {
        public const int InvalidTextErrorCode = 4002;
        public const int InvalidLocationErrorCode = 4005;

        public AddBookNoteCommand(Guid activeBookId, string note)
        {
            ActiveBookId = activeBookId;
            Note = note;
        }
    }
}
