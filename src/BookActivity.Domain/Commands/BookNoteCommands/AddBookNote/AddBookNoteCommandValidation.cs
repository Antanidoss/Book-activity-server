using FluentValidation;
using FluentValidation.Results;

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
        RuleFor(command => command).Custom((command, context) =>
        {
            if ((command.QuoteFileVersion.HasValue || command.QuoteLocation != null) &&
                (!command.IsQuote || !command.QuoteFileVersion.HasValue
                    || string.IsNullOrWhiteSpace(command.QuoteLocation) ||
                 command.QuoteLocation.Length > 2048))
                context.AddFailure(new ValidationFailure("", "Invalid quote location or file version."));
        });
    }
}
