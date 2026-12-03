using BookActivity.Api.Reader;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using UglyToad.PdfPig;
using BookActivity.Domain.Commands.ActiveBookCommands.AddActiveBook;
using BookActivity.Domain.Interfaces;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/reader/{activeBookId:guid}/file")]
public sealed class ReaderFileController(BookActivityContext db, CurrentUser currentUser) : ControllerBase
{
    [HttpPost("/api/reader")]
    [RequestSizeLimit(ReaderFileValidation.MaxBytes + 65536)]
    public async Task<IActionResult> Create([FromForm] Guid bookId, [FromForm] IFormFile file, [FromServices] IMediatorHandler mediator, CancellationToken cancellationToken)
    {
        if (!await db.Books.AnyAsync(book => book.Id == bookId, cancellationToken)) return NotFound();
        if (file == null || file.Length <= 0 || file.Length > ReaderFileValidation.MaxBytes) return BadRequest("Invalid file size.");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.AcquireLockAsync($"reader-create:{currentUser.Id}:{bookId}", cancellationToken);
        var existing = await db.ActiveBooks.AsNoTracking().Where(book => book.UserId == currentUser.Id && book.BookId == bookId)
            .Select(book => new { book.Id }).FirstOrDefaultAsync(cancellationToken);
        if (existing != null)
        {
            var content = await db.ReaderFiles.AsNoTracking().Where(reader => reader.ActiveBookId == existing.Id).Select(reader => reader.Content).SingleOrDefaultAsync(cancellationToken);
            if (content == null || content.Length != file.Length) return Conflict("The book is already active with a different file.");
            await using var input = file.OpenReadStream();
            using var supplied = new MemoryStream();
            await input.CopyToAsync(supplied, cancellationToken);
            return content.AsSpan().SequenceEqual(supplied.ToArray()) ? Ok(new { ActiveBookId = existing.Id }) : Conflict("The book is already active with a different file.");
        }
        var command = new AddActiveBookCommand { BookId = bookId, UserId = currentUser.Id, TotalNumberPages = null, NumberPagesRead = 0 };
        var result = await mediator.SendCommandAsync(command, cancellationToken);
        if (!result.IsValid) return BadRequest(result.Errors.Select(error => error.ErrorMessage));
        var uploaded = await Upload(command.Id, file, cancellationToken, createOnly: true);
        if (uploaded is not OkObjectResult) return uploaded;
        await transaction.CommitAsync(cancellationToken);
        return Ok(new { ActiveBookId = command.Id });
    }

    [HttpPost]
    [RequestSizeLimit(ReaderFileValidation.MaxBytes + 65536)]
    public async Task<IActionResult> Upload(Guid activeBookId, IFormFile file, CancellationToken cancellationToken, [FromQuery] bool createOnly = false)
    {
        var activeBook = await db.ActiveBooks.AsNoTracking().Where(b => b.Id == activeBookId && b.UserId == currentUser.Id)
            .Select(b => new { b.NumberPagesRead }).SingleOrDefaultAsync(cancellationToken);
        if (activeBook == null) return NotFound();
        if (file == null || file.Length <= 0 || file.Length > ReaderFileValidation.MaxBytes) return BadRequest("Invalid file size.");
        var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
        if (name.Length > 255) return BadRequest("File name is too long.");
        await using var input = file.OpenReadStream();
        using var output = new MemoryStream();
        await input.CopyToAsync(output, cancellationToken);
        var content = output.ToArray();
        if (!ReaderFileValidation.IsSupported(name, content)) return BadRequest("Invalid or unsupported file.");
        int? totalPages = null;
        if (Path.GetExtension(name).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var document = PdfDocument.Open(content);
                totalPages = document.NumberOfPages;
                if (totalPages < 1) return BadRequest("The PDF has no pages.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { return BadRequest("The PDF could not be opened."); }
        }
        await using var transaction = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        var existing = await db.ReaderFiles.Where(f => f.ActiveBookId == activeBookId)
            .Select(f => new { f.PositionVersion }).SingleOrDefaultAsync(cancellationToken);
        if (createOnly && existing != null) return Conflict("A file is already attached.");
        var version = Guid.NewGuid();
        var positionVersion = Guid.NewGuid();
        var position = totalPages.HasValue && activeBook.NumberPagesRead > 0 ? $"page:{activeBook.NumberPagesRead}" : null;
        if (existing != null)
        {
            var updated = await db.ReaderFiles.Where(f => f.ActiveBookId == activeBookId && f.PositionVersion == existing.PositionVersion)
                .ExecuteUpdateAsync(setters => setters.SetProperty(f => f.FileName, name)
                    .SetProperty(f => f.Content, content)
                    .SetProperty(f => f.Version, version)
                    .SetProperty(f => f.PositionVersion, positionVersion)
                    .SetProperty(f => f.Position, position), cancellationToken);
            if (updated != 1) return Conflict();
        }
        else
        {
            db.ReaderFiles.Add(new ReaderFile { ActiveBookId = activeBookId, FileName = name, Content = content, Version = version, PositionVersion = positionVersion, Position = position });
            try { await db.SaveChangesAsync(cancellationToken); }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } or SqlException { Number: 2601 or 2627 }) { return Conflict(); }
        }
        if (totalPages.HasValue)
        {
            var changed = await db.ActiveBooks.Where(b => b.Id == activeBookId && b.UserId == currentUser.Id && b.NumberPagesRead <= totalPages.Value)
                .ExecuteUpdateAsync(setters => setters.SetProperty(b => b.TotalNumberPages, totalPages.Value), cancellationToken);
            if (changed != 1) return Conflict("The file has fewer pages than the saved reading progress.");
        }
        if (transaction != null) await transaction.CommitAsync(cancellationToken);
        return Ok(new { Version = version, FileName = name, TotalNumberPages = totalPages });
    }

    [HttpGet]
    public async Task<IActionResult> Download(Guid activeBookId, CancellationToken cancellationToken, [FromQuery] Guid? version = null)
    {
        var file = await db.ReaderFiles.AsNoTracking().SingleOrDefaultAsync(f => f.ActiveBookId == activeBookId && f.ActiveBook.UserId == currentUser.Id, cancellationToken);
        if (file == null) return NotFound();
        if (version.HasValue && file.Version != version.Value) return Conflict();
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(file.Content, "application/octet-stream", file.FileName);
    }

    [HttpDelete]
    public async Task<IActionResult> Delete(Guid activeBookId, [FromQuery] Guid? version, CancellationToken cancellationToken)
    {
        if (!version.HasValue || version.Value == Guid.Empty) return BadRequest();
        var files = db.ReaderFiles.Where(f => f.ActiveBookId == activeBookId && f.ActiveBook.UserId == currentUser.Id);
        var deleted = await files.Where(f => f.Version == version.Value).ExecuteDeleteAsync(cancellationToken);
        if (deleted == 1) return NoContent();
        return await files.AnyAsync(cancellationToken) ? Conflict() : NotFound();
    }
}
