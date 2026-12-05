using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using FluentValidation.Results;
using MediatR;

namespace BookActivity.Domain.Commands;

public sealed class CommandValidationBehavior<TCommand>(IValidator<TCommand> validator,
    bool updateCommandResult = true) :
    IPipelineBehavior<TCommand, ValidationResult> where TCommand : Command
{
    public async Task<ValidationResult> Handle(TCommand request, RequestHandlerDelegate<ValidationResult> next,
        CancellationToken cancellationToken)
    {
        var result = await validator.ValidateAsync(request, cancellationToken);
        if (!result.IsValid)
        {
            if (updateCommandResult)
                request.ValidationResult = result;
            return result;
        }

        return await next(cancellationToken);
    }
}
