using System;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Commands.BookCommands;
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

        protected void AddError(string message, int? errorCode = null)
        {
            ValidationResult.Errors.Add(new ValidationFailure(string.Empty, message) { ErrorCode = errorCode?.ToString() });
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
            catch (DbUpdateException exception) when (dbContext.IsBookTitleConflict(exception))
            {
                dbContext.ClearChangeTracker();
                ValidationResult.Errors.Add(new ValidationFailure(nameof(BookCommand.Title),
                    "A book with this title already exists.")
                {
                    ErrorCode = BookCommand.DuplicateTitleErrorCode.ToString()
                });
            }
            catch (DbUpdateException exception) when (dbContext.IsMissingBookSelection(exception))
            {
                dbContext.ClearChangeTracker();
                AddError("Select available authors and categories.", BookCommand.MissingSelectionErrorCode);
            }

            return ValidationResult;
        }
    }
}
