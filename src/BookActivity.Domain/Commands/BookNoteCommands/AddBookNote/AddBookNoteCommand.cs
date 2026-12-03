using System;

namespace BookActivity.Domain.Commands.BookNoteCommands.AddBookNote
{
    public class AddBookNoteCommand : BookNoteCommand
    {
        public AddBookNoteCommand(Guid activeBookId, string note)
        {
            ActiveBookId = activeBookId;
            Note = note;
        }
    }
}
