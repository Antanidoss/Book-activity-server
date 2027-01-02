using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Cache;
using BookActivity.Domain.Commands.ActiveBookCommands.AddActiveBook;
using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Domain.Commands.Shelves;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using UglyToad.PdfPig;

namespace BookActivity.Infrastructure.Data.Reader;

internal sealed class ReaderFileHandler(IDbContext db, IMediatorHandler mediator) :
    IRequestHandler<CreateReaderBook, ReaderFileResult>, IRequestHandler<CreateCompletedBook, ReaderFileResult>,
    IRequestHandler<CreatePublicBook, ReaderFileResult>,
    IRequestHandler<CreatePaperBook, ReaderFileResult>,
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
                .Where(reader => reader.ActiveBookId == existing.Id && reader.Content.Length == request.Upload.Length)
                .Select(reader => reader.Content).SingleOrDefaultAsync(ct);
            if (content == null || !await MatchesAsync(request.Upload, content, ct))
            {
                return new(ReaderFileStatus.Conflict, "The book is already active with a different file.");
            }

            return await FinishStart(transaction, request.UserId, request.BookId, existing.Id, request.ShelfIds, ct);
        }

        var command = new AddActiveBookCommand
        {
            BookId = request.BookId,
            UserId = request.UserId
        };
        var result = await mediator.SendCommandAsync(command, ct);
        if (!result.IsValid)
            return new(ReaderFileStatus.Invalid, Errors: result.Errors.Select(error => error.ErrorMessage).ToArray());

        var uploaded = await Upload(command.Id, request.UserId, request.Upload, true, ct);
        if (uploaded.Status != ReaderFileStatus.Ok)
            return uploaded;

        return await FinishStart(transaction, request.UserId, request.BookId, command.Id, request.ShelfIds, ct);
    }

    private static async Task<bool> MatchesAsync(ReaderUpload upload, byte[] content, CancellationToken ct)
    {
        await using var input = upload.OpenReadStream();
        var buffer = new byte[Math.Min(content.Length, 64 * 1024)];
        var offset = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) != 0)
        {
            if (read > content.Length - offset || !content.AsSpan(offset, read).SequenceEqual(buffer.AsSpan(0, read)))
            {
                return false;
            }

            offset += read;
        }

        return offset == content.Length;
    }

    public Task<ReaderFileResult> Handle(CreatePublicBook request, CancellationToken ct) =>
        CreateWithoutUpload(request.BookId, request.UserId, null, 0, request.ShelfIds, ct, usePublicEdition: true);

    public Task<ReaderFileResult> Handle(CreateCompletedBook request, CancellationToken ct) =>
        CreateWithoutUpload(request.BookId, request.UserId, null, 0, request.ShelfIds, ct);

    public Task<ReaderFileResult> Handle(CreatePaperBook request, CancellationToken ct) =>
        CreateWithoutUpload(request.BookId, request.UserId, request.TotalPages, request.CurrentPage, request.ShelfIds, ct);

    private async Task<ReaderFileResult> CreateWithoutUpload(Guid bookId, Guid userId, int? totalPages,
        int currentPage, Guid[] shelfIds, CancellationToken ct, bool usePublicEdition = false)
    {
        if (totalPages.HasValue && (totalPages <= 0 || currentPage < 0 || currentPage > totalPages))
        {
            return new(ReaderFileStatus.Invalid);
        }

        var catalog = await db.Books.Where(book => book.Id == bookId)
            .Select(book => new { book.PublicEditionId }).SingleOrDefaultAsync(ct);
        if (catalog == null || usePublicEdition && catalog.PublicEditionId == null)
        {
            return new(ReaderFileStatus.NotFound);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.AcquireLockAsync($"reader-create:{userId}:{bookId}", ct);
        var existing = await db.ActiveBooks.AsNoTracking().Where(book => book.UserId == userId
            && book.BookId == bookId)
            .Select(book => new { book.Id, book.ReadingFraction, book.PaperPageCount }).FirstOrDefaultAsync(ct);
        if (existing != null)
        {
            if (usePublicEdition && existing.PaperPageCount == null)
            {
                var file = await db.ReaderFiles.Where(f => f.ActiveBookId == existing.Id)
                    .Select(f => new { f.PublicEditionId }).SingleOrDefaultAsync(ct);
                if (file == null)
                {
                    return await AttachEdition(existing.Id);
                }

                if (file.PublicEditionId == catalog.PublicEditionId)
                {
                    return await FinishStart(transaction, userId, bookId, existing.Id, shelfIds, ct);
                }
            }

            var sameBook = totalPages.HasValue
                ? existing.PaperPageCount == totalPages &&
                    existing.ReadingFraction >= (double)currentPage / totalPages.Value
                : existing.ReadingFraction >= 1;
            if (usePublicEdition || !sameBook)
            {
                return new(ReaderFileStatus.Conflict, "The book is already active.");
            }

            return await FinishStart(transaction, userId, bookId, existing.Id, shelfIds, ct);
        }

        var command = new AddActiveBookCommand
        {
            BookId = bookId,
            UserId = userId,
            Completed = !usePublicEdition && !totalPages.HasValue,
            PaperPageCount = totalPages,
            StartingPage = currentPage
        };
        var result = await mediator.SendCommandAsync(command, ct);
        if (!result.IsValid)
            return new(ReaderFileStatus.Invalid, Errors: result.Errors.Select(error => error.ErrorMessage).ToArray());

        return usePublicEdition
            ? await AttachEdition(command.Id)
            : await FinishStart(transaction, userId, bookId, command.Id, shelfIds, ct);

        async Task<ReaderFileResult> AttachEdition(Guid activeBookId)
        {
            db.ReaderFiles.Add(new ReaderFile
            {
                ActiveBookId = activeBookId,
                PublicEditionId = catalog.PublicEditionId,
                FileName = "book.epub",
                Content = [],
                Version = Guid.NewGuid(),
                PositionVersion = Guid.NewGuid()
            });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is
                PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return new(ReaderFileStatus.Conflict);
            }

            return await FinishStart(transaction, userId, bookId, activeBookId, shelfIds, ct);
        }
    }

    private async Task<ReaderFileResult> FinishStart(
        IDbContextTransaction transaction, Guid userId, Guid bookId, Guid activeBookId, Guid[] shelfIds,
        CancellationToken ct)
    {
        if (shelfIds is { Length: > 0 })
        {
            var ids = shelfIds.Distinct().Order().ToArray();
            foreach (var id in ids)
            {
                await db.AcquireLockAsync($"shelf:{userId}:{id}", ct);
            }

            var shelves = await db.BookShelves
                .Where(s => s.UserId == userId && ids.Contains(s.Id))
                .Select(s => new { s.Id, ContainsBook = s.Items.Any(i => i.BookId == bookId) })
                .ToArrayAsync(ct);
            if (shelves.Length != ids.Length)
            {
                return new(ReaderFileStatus.MissingShelf);
            }

            foreach (var shelf in shelves.Where(s => !s.ContainsBook))
            {
                db.BookShelfItems.Add(new BookShelfItem { ShelfId = shelf.Id, BookId = bookId });
            }

            await db.SaveChangesAsync(ct);
            db.InvalidateAfterCommit(CatalogPart.Shelves, userId);
        }

        await LibraryPlans.RemoveAsync(db, userId, bookId, ct);
        db.InvalidateAfterCommit(CatalogPart.LibraryPage, userId);
        await transaction.CommitAsync(ct);

        return new(ReaderFileStatus.Ok, ActiveBookId: activeBookId);
    }

    public Task<ReaderFileResult> Handle(UploadReaderFile request, CancellationToken ct) =>
        Upload(request.ActiveBookId, request.UserId, request.Upload, request.CreateOnly, ct);

    private async Task<ReaderFileResult> Upload(Guid activeBookId, Guid userId, ReaderUpload file, bool createOnly,
        CancellationToken ct)
    {
        var activeBook = await db.ActiveBooks.AsNoTracking().Where(b => b.Id == activeBookId && b.UserId == userId)
            .Select(b => new { b.ReadingFraction, b.PaperPageCount }).SingleOrDefaultAsync(ct);
        if (activeBook == null)
            return new(ReaderFileStatus.NotFound);
        if (activeBook.PaperPageCount.HasValue)
        {
            return new(ReaderFileStatus.Conflict);
        }

        var validation = new ReaderUploadValidation().Validate((file, true));
        if (!validation.IsValid)
            return new(ReaderFileStatus.Invalid, validation.Errors[0].ErrorMessage);

        var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
        await using var input = file.OpenReadStream();
        var content = new byte[file.Length];
        if (await input.ReadAtLeastAsync(content, content.Length, throwOnEndOfStream: false, ct) != content.Length ||
            await input.ReadAsync(new byte[1], ct) != 0)
        {
            return new(ReaderFileStatus.Invalid, "Invalid file size.");
        }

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
            .Select(f => new { f.PositionVersion, f.PageCount, f.Position, f.FarthestPageRead }).SingleOrDefaultAsync(ct);
        if (createOnly && existing != null)
            return new(ReaderFileStatus.Conflict, "A file is already attached.");

        var version = Guid.NewGuid();
        var positionVersion = Guid.NewGuid();
        var farthestPageRead = totalPages.HasValue && existing?.PageCount != null ? existing.FarthestPageRead : 0;
        if (totalPages.HasValue && farthestPageRead > totalPages.Value)
            return new(ReaderFileStatus.Conflict, "The file has fewer pages than the saved progress.");
        var position = totalPages.HasValue && existing?.PageCount != null ? existing.Position : null;
        if (existing != null)
        {
            var updated = await db.ReaderFiles.Where(f => f.ActiveBookId == activeBookId
                && f.PositionVersion == existing.PositionVersion)
                .ExecuteUpdateAsync(setters => setters.SetProperty(f => f.FileName, name)
                    .SetProperty(f => f.Content, content)
                    .SetProperty(f => f.PublicEditionId, (Guid?)null)
                    .SetProperty(f => f.Version, version)
                    .SetProperty(f => f.PositionVersion, positionVersion)
                    .SetProperty(f => f.PageCount, totalPages)
                    .SetProperty(f => f.FarthestPageRead, farthestPageRead)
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
                PageCount = totalPages,
                Position = position
            });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is
                PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return new(ReaderFileStatus.Conflict);
            }
        }

        var locked = await db.ActiveBooks.Where(b => b.Id == activeBookId && b.UserId == userId &&
                b.ReadingFraction == activeBook.ReadingFraction)
            .ExecuteUpdateAsync(setters => setters.SetProperty(b => b.ReadingFraction, b => b.ReadingFraction), ct);
        if (locked != 1)
            return new(ReaderFileStatus.Conflict, "Reading progress changed.");

        db.InvalidateAfterCommit(CatalogPart.LibraryPage, userId);
        db.InvalidateAfterCommit(CatalogPart.Diary, userId);
        if (transaction != null)
            await transaction.CommitAsync(ct);
        return new(ReaderFileStatus.Ok, File: new(version, name, totalPages));
    }

    public async Task<ReaderFileResult> Handle(DownloadReaderFile request, CancellationToken ct)
    {
        // Slice bytea in PostgreSQL so each PDF range does not materialize the full book.
        var file = request.Range is { } range
            ? await db.Database.SqlQuery<ReaderFileData>($"""
                SELECT f."Version", f."FileName", f."PageCount" AS "TotalNumberPages",
                    substring(coalesce(e."Content", f."Content") FROM {range.Offset + 1} FOR {range.Count}) AS "Content",
                    octet_length(coalesce(e."Content", f."Content")) AS "FileLength"
                FROM reader_files f JOIN active_books b ON b."Id" = f."ActiveBookId"
                LEFT JOIN public_editions e ON e."Id" = f."PublicEditionId"
                WHERE f."ActiveBookId" = {request.ActiveBookId} AND b."UserId" = {request.UserId}
                """).SingleOrDefaultAsync(ct)
            : await db.ReaderFiles.Where(f => f.ActiveBookId == request.ActiveBookId &&
                    f.ActiveBook.UserId == request.UserId)
                .Select(f => new ReaderFileData(f.Version, f.FileName, f.PageCount,
                    f.PublicEditionId == null ? f.Content :
                        db.PublicEditions.Where(e => e.Id == f.PublicEditionId).Select(e => e.Content).Single(), null))
                .SingleOrDefaultAsync(ct);

        if (file == null)
            return new(ReaderFileStatus.NotFound);
        if (request.Version.HasValue && file.Version != request.Version.Value)
            return new(ReaderFileStatus.Conflict);

        return new(ReaderFileStatus.Ok, File: file);
    }

    public async Task<ReaderFileResult> Handle(DeleteReaderFile request, CancellationToken ct)
    {
        if (!new DeleteReaderFileValidation().Validate(request).IsValid)
            return new(ReaderFileStatus.Invalid);

        var files = db.ReaderFiles.Where(f => f.ActiveBookId == request.ActiveBookId
            && f.ActiveBook.UserId == request.UserId);
        var deleted = await files.Where(f => f.Version == request.Version.Value).ExecuteDeleteAsync(ct);
        if (deleted == 1)
        {
            db.InvalidateAfterCommit(CatalogPart.LibraryPage, request.UserId);
            db.InvalidateAfterCommit(CatalogPart.Diary, request.UserId);
            return new(ReaderFileStatus.Ok);
        }

        return new(await files.AnyAsync(ct) ? ReaderFileStatus.Conflict : ReaderFileStatus.NotFound);
    }
}
