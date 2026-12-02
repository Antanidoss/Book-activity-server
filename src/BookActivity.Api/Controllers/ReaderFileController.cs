using BookActivity.Api.Reader;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/reader/{activeBookId:guid}/file")]
public sealed class ReaderFileController(BookActivityContext db, CurrentUser currentUser) : ControllerBase
{
    [HttpPost]
    [RequestSizeLimit(ReaderFileValidation.MaxBytes + 65536)]
    public async Task<IActionResult> Upload(Guid activeBookId, IFormFile file, CancellationToken cancellationToken)
    {
        if (!await db.ActiveBooks.AnyAsync(b => b.Id == activeBookId && b.UserId == currentUser.Id, cancellationToken)) return NotFound();
        if (file == null || file.Length <= 0 || file.Length > ReaderFileValidation.MaxBytes) return BadRequest("Invalid file size.");
        var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
        if (name.Length > 255) return BadRequest("File name is too long.");
        await using var input = file.OpenReadStream();
        using var output = new MemoryStream();
        await input.CopyToAsync(output, cancellationToken);
        var content = output.ToArray();
        if (!ReaderFileValidation.IsSupported(name, content)) return BadRequest("Invalid or unsupported file.");
        var existing = await db.ReaderFiles.Where(f => f.ActiveBookId == activeBookId)
            .Select(f => new { f.PositionVersion }).SingleOrDefaultAsync(cancellationToken);
        var version = Guid.NewGuid();
        var positionVersion = Guid.NewGuid();
        if (existing != null)
        {
            var updated = await db.ReaderFiles.Where(f => f.ActiveBookId == activeBookId && f.PositionVersion == existing.PositionVersion)
                .ExecuteUpdateAsync(setters => setters.SetProperty(f => f.FileName, name)
                    .SetProperty(f => f.Content, content)
                    .SetProperty(f => f.Version, version)
                    .SetProperty(f => f.PositionVersion, positionVersion)
                    .SetProperty(f => f.Position, (string)null), cancellationToken);
            if (updated != 1) return Conflict();
        }
        else
        {
            db.ReaderFiles.Add(new ReaderFile { ActiveBookId = activeBookId, FileName = name, Content = content, Version = version, PositionVersion = positionVersion });
            try { await db.SaveChangesAsync(cancellationToken); }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } or SqlException { Number: 2601 or 2627 }) { return Conflict(); }
        }
        return Ok(new { Version = version, FileName = name });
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
