using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api.Controllers;

[Route("category")]
[Authorize(Roles = RoleNamesConstants.Admin)]
public sealed class CategoryController(IDbContext db) : ControllerBase
{
    [HttpPost("add")]
    public async Task<IActionResult> Add([FromBody] CreateCategory request, CancellationToken cancellationToken)
    {
        var title = request?.Title?.Trim();
        if (string.IsNullOrEmpty(title) || title.Length > 100)
            return BadRequest("Category title must contain 1 to 100 characters.");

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
        return Ok(new { id = category.Id, title = category.Title });
    }

    public sealed class CreateCategory
    {
        public string Title { get; set; }
    }
}
