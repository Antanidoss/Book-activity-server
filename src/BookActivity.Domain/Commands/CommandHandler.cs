using System;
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

        protected Task<ValidationResult> Commit(IDbContext dbContext, CancellationToken cancellationToken = default) =>
            Commit(dbContext, () => dbContext.SaveCommandChangesAsync(cancellationToken));

        protected async Task<ValidationResult> Commit(IDbContext dbContext, Func<Task> save)
        {
            try
            {
                await save();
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
