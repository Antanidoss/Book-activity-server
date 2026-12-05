using BookActivity.Domain.Interfaces;
using FluentValidation.Results;
using System.Threading.Tasks;
using System.Threading;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands
{
    public abstract class CommandHandler
    {
        protected ValidationResult ValidationResult;

        protected CommandHandler()
        {
            ValidationResult = new ValidationResult();
        }

        protected void AddError(string mensagem)
        {
            ValidationResult.Errors.Add(new ValidationFailure(string.Empty, mensagem));
        }

        protected async Task<ValidationResult> Commit(IDbContext dbContext,
            CancellationToken cancellationToken = default)
        {
            try
            {
                await dbContext.SaveCommandChangesAsync(cancellationToken: cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                dbContext.ClearChangeTracker();
                AddError("The record changed. Reload it and try again.");
            }

            return ValidationResult;
        }
    }
}
