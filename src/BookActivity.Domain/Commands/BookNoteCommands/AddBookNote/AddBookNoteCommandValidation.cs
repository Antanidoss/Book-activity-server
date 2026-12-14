using FluentValidation;

namespace BookActivity.Domain.Commands.BookNoteCommands.AddBookNote;

public sealed class AddBookNoteCommandValidation : AbstractValidator<AddBookNoteCommand>
{
    public AddBookNoteCommandValidation()
    {
        ClassLevelCascadeMode = CascadeMode.Stop;
        RuleFor(command => command.Note)
            .Must(note => !string.IsNullOrWhiteSpace(note) && note.Length <= 3000 && !note.Contains('\0'))
            .WithMessage("Note text must contain 1 to 3000 characters.")
            .WithErrorCode(AddBookNoteCommand.InvalidTextErrorCode.ToString());
        RuleFor(command => command.QuoteLocation)
            .Must(location => location?.Contains('\0') != true)
            .WithMessage("Invalid note position.")
            .WithErrorCode(AddBookNoteCommand.InvalidLocationErrorCode.ToString());
        RuleFor(command => command)
            .Must(command => command.IsQuote && command.QuoteFileVersion.HasValue &&
                !string.IsNullOrWhiteSpace(command.QuoteLocation) && command.QuoteLocation.Length <= 2048)
            .When(command => command.QuoteFileVersion.HasValue || command.QuoteLocation != null)
            .WithMessage("Invalid quote location or file version.")
            .WithErrorCode(AddBookNoteCommand.InvalidLocationErrorCode.ToString());
    }
}
