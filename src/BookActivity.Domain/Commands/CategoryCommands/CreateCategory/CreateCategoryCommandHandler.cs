using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.CategoryCommands.CreateCategory;

internal sealed class CreateCategoryCommandHandler(IDbContext db) : IRequestHandler<CreateCategoryCommand, CategoryResult>
{
    public async Task<CategoryResult> Handle(CreateCategoryCommand request, CancellationToken cancellationToken)
    {
        var title = request.Title?.Trim();
        if (string.IsNullOrEmpty(title) || title.Length > 100 || title.Contains('\0'))
            return null;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AcquireLockAsync("category:create", cancellationToken);
        var category = await db.Categories.FirstOrDefaultAsync(c => c.Title.ToLower() == title.ToLower(), cancellationToken);

        if (category == null)
        {
            category = new Category(title);
            await db.Categories.AddAsync(category, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new CategoryResult(category.Id, category.Title);
    }
}
