using FluentValidation;

namespace BookActivity.Infrastructure.Data.Reader;

public sealed class ReaderFileContentValidation : AbstractValidator<(string Name, byte[] Content)>
{
    public ReaderFileContentValidation()
    {
        RuleFor(input => input)
            .Must(input => ReaderFileValidation.IsSupported(input.Name, input.Content))
            .WithMessage("Invalid or unsupported file.");
    }
}
