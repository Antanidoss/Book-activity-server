using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Commands.ActiveBookCommands.AddActiveBook;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using UglyToad.PdfPig;

namespace BookActivity.Infrastructure.Data.Reader;

internal sealed class ReaderFileHandler(IDbContext db, IMediatorHandler mediator) :
    IRequestHandler<CreateReaderBook, ReaderFileResult>, IRequestHandler<CreateCompletedBook, ReaderFileResult>,
    IRequestHandler<UploadReaderFile, ReaderFileResult>,
    IRequestHandler<DownloadReaderFile, ReaderFileResult>, IRequestHandler<DeleteReaderFile, ReaderFileResult>
{
    public async Task<ReaderFileResult> Handle(CreateReaderBook request, CancellationToken ct)
    {
        if (!await db.Books.AnyAsync(book => book.Id == request.BookId, ct))
            return new(ReaderFileStatus.NotFound);
        var validation = new ReaderUploadValidation().Validate((request.Upload, false));
        if (!validation.IsValid)
            return new(ReaderFileStatus.Invalid, validation.Errors[0].ErrorMessage);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"reader-create:{request.UserId}:{request.BookId}", ct);
        var existing = await db.ActiveBooks.AsNoTracking().Where(book => book.UserId == request.UserId
            && book.BookId == request.BookId)
            .Select(book => new { book.Id }).FirstOrDefaultAsync(ct);
        if (existing != null)
        {
            var content = await db.ReaderFiles.AsNoTracking()
                .Where(reader => reader.ActiveBookId == existing.Id)
                .Select(reader => reader.Content).SingleOrDefaultAsync(ct);
            if (content == null || content.Length != request.Upload.Length)
                return new(ReaderFileStatus.Conflict, "The book is already active with a different file.");

            await using var input = request.Upload.OpenReadStream();
            using var supplied = new MemoryStream();
            await input.CopyToAsync(supplied, ct);
            return content.AsSpan().SequenceEqual(supplied.ToArray())
                ? new(ReaderFileStatus.Ok, ActiveBookId: existing.Id)
                : new(ReaderFileStatus.Conflict, "The book is already active with a different file.");
        }

        var command = new AddActiveBookCommand
        {
            BookId = request.BookId,
            UserId = request.UserId,
            TotalNumberPages = null,
            NumberPagesRead = 0
        };
        var result = await mediator.SendCommandAsync(command, ct);
        if (!result.IsValid)
            return new(ReaderFileStatus.Invalid, Errors: result.Errors.Select(error => error.ErrorMessage).ToArray());

        var uploaded = await Upload(command.Id, request.UserId, request.Upload, true, ct);
        if (uploaded.Status != ReaderFileStatus.Ok)
            return uploaded;

        await transaction.CommitAsync(ct);
        return new(ReaderFileStatus.Ok, ActiveBookId: command.Id);
    }

    public async Task<ReaderFileResult> Handle(CreateCompletedBook request, CancellationToken ct)
    {
        if (!await db.Books.AnyAsync(book => book.Id == request.BookId, ct))
            return new(ReaderFileStatus.NotFound);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"reader-create:{request.UserId}:{request.BookId}", ct);
        var existing = await db.ActiveBooks.AsNoTracking().Where(book => book.UserId == request.UserId
            && book.BookId == request.BookId)
            .Select(book => new { book.Id, book.ReadingFraction }).FirstOrDefaultAsync(ct);
        if (existing != null)
            return existing.ReadingFraction >= 1
                ? new(ReaderFileStatus.Ok, ActiveBookId: existing.Id)
                : new(ReaderFileStatus.Conflict, "The book is already active.");

        var command = new AddActiveBookCommand { BookId = request.BookId, UserId = request.UserId, Completed = true };
        var result = await mediator.SendCommandAsync(command, ct);
        if (!result.IsValid)
            return new(ReaderFileStatus.Invalid, Errors: result.Errors.Select(error => error.ErrorMessage).ToArray());

        await transaction.CommitAsync(ct);
        return new(ReaderFileStatus.Ok, ActiveBookId: command.Id);
    }

    public Task<ReaderFileResult> Handle(UploadReaderFile request, CancellationToken ct) =>
        Upload(request.ActiveBookId, request.UserId, request.Upload, request.CreateOnly, ct);

    private async Task<ReaderFileResult> Upload(Guid activeBookId, Guid userId, ReaderUpload file, bool createOnly,
        CancellationToken ct)
    {
        var activeBook = await db.ActiveBooks.AsNoTracking().Where(b => b.Id == activeBookId && b.UserId == userId)
            .Select(b => new { b.NumberPagesRead }).SingleOrDefaultAsync(ct);
        if (activeBook == null)
            return new(ReaderFileStatus.NotFound);
        var validation = new ReaderUploadValidation().Validate((file, true));
        if (!validation.IsValid)
            return new(ReaderFileStatus.Invalid, validation.Errors[0].ErrorMessage);

        var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
        await using var input = file.OpenReadStream();
        using var output = new MemoryStream();
        await input.CopyToAsync(output, ct);
        var content = output.ToArray();
        var contentValidation = new ReaderFileContentValidation().Validate((name, content));
        if (!contentValidation.IsValid)
            return new(ReaderFileStatus.Invalid, contentValidation.Errors[0].ErrorMessage);

        int? totalPages = null;
        if (Path.GetExtension(name).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var document = PdfDocument.Open(content);
                totalPages = document.NumberOfPages;
                if (totalPages < 1)
                    return new(ReaderFileStatus.Invalid, "The PDF has no pages.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new(ReaderFileStatus.Invalid, "The PDF could not be opened.");
            }
        }

        await using var transaction = db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(ct) : null;
        var existing = await db.ReaderFiles.Where(f => f.ActiveBookId == activeBookId)
            .Select(f => new { f.PositionVersion }).SingleOrDefaultAsync(ct);
        if (createOnly && existing != null)
            return new(ReaderFileStatus.Conflict, "A file is already attached.");

        var version = Guid.NewGuid();
        var positionVersion = Guid.NewGuid();
        var position = totalPages.HasValue && activeBook.NumberPagesRead > 0
            ? $"page:{activeBook.NumberPagesRead}" : null;
        if (existing != null)
        {
            var updated = await db.ReaderFiles.Where(f => f.ActiveBookId == activeBookId
                && f.PositionVersion == existing.PositionVersion)
                .ExecuteUpdateAsync(setters => setters.SetProperty(f => f.FileName, name)
                    .SetProperty(f => f.Content, content)
                    .SetProperty(f => f.Version, version)
                    .SetProperty(f => f.PositionVersion, positionVersion)
                    .SetProperty(f => f.Position, position), ct);
            if (updated != 1)
                return new(ReaderFileStatus.Conflict);
        }
        else
        {
            db.ReaderFiles.Add(new ReaderFile
            {
                ActiveBookId = activeBookId,
                FileName = name,
                Content = content,
                Version = version,
                PositionVersion = positionVersion,
                Position = position
            });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is
                PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } or
                SqlException { Number: 2601 or 2627 })
            {
                return new(ReaderFileStatus.Conflict);
            }
        }

        if (totalPages.HasValue)
        {
            var changed = await db.ActiveBooks.Where(b => b.Id == activeBookId && b.UserId == userId &&
                b.NumberPagesRead == activeBook.NumberPagesRead && b.NumberPagesRead <= totalPages.Value)
                .ExecuteUpdateAsync(setters => setters.SetProperty(b => b.TotalNumberPages, totalPages.Value)
                    .SetProperty(b => b.ReadingFraction,
                        b => b.ReadingFraction < (double)b.NumberPagesRead / totalPages.Value
                        ? (double)b.NumberPagesRead / totalPages.Value : b.ReadingFraction), ct);
            if (changed != 1)
                return new(ReaderFileStatus.Conflict,
                    "Reading progress changed or the file has fewer pages than the saved progress.");
        }

        if (transaction != null)
            await transaction.CommitAsync(ct);
        return new(ReaderFileStatus.Ok, File: new(version, name, totalPages));
    }

    public async Task<ReaderFileResult> Handle(DownloadReaderFile request, CancellationToken ct)
    {
        var file = await db.ReaderFiles.AsNoTracking().SingleOrDefaultAsync(
            f => f.ActiveBookId == request.ActiveBookId && f.ActiveBook.UserId == request.UserId, ct);
        if (file == null)
            return new(ReaderFileStatus.NotFound);
        if (request.Version.HasValue && file.Version != request.Version.Value)
            return new(ReaderFileStatus.Conflict);
        return new(ReaderFileStatus.Ok, File: new(file.Version, file.FileName, Content: file.Content));
    }

    public async Task<ReaderFileResult> Handle(DeleteReaderFile request, CancellationToken ct)
    {
        if (!new DeleteReaderFileValidation().Validate(request).IsValid)
            return new(ReaderFileStatus.Invalid);

        var files = db.ReaderFiles.Where(f => f.ActiveBookId == request.ActiveBookId
            && f.ActiveBook.UserId == request.UserId);
        var deleted = await files.Where(f => f.Version == request.Version.Value).ExecuteDeleteAsync(ct);
        if (deleted == 1)
            return new(ReaderFileStatus.Ok);
        return new(await files.AnyAsync(ct) ? ReaderFileStatus.Conflict : ReaderFileStatus.NotFound);
    }
}
