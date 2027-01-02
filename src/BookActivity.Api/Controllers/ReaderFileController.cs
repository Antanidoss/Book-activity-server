using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Infrastructure.Data.Reader;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/reader/{activeBookId:guid}/file")]
public sealed class ReaderFileController(ISender mediator, CurrentUser currentUser) : ControllerBase
{
    [HttpPost("/api/reader")]
    [RequestSizeLimit(ReaderFileValidation.MaxBytes + 65536)]
    public async Task<IActionResult> Create(
        [FromForm] Guid bookId, IFormFile file, CancellationToken cancellationToken, [FromQuery] Guid[] shelfIds = null)
    {
        var result = await mediator.Send(new CreateReaderBook(bookId, currentUser.Id, ToUpload(file), shelfIds),
            cancellationToken);
        return result.Status == ReaderFileStatus.Ok ? Ok(new
        {
            result.ActiveBookId
        }) : Error(result);
    }

    [HttpPost("/api/reader/public")]
    public async Task<IActionResult> CreatePublic(
        [FromBody] Guid bookId, CancellationToken ct, [FromQuery] Guid[] shelfIds = null)
    {
        var result = await mediator.Send(new CreatePublicBook(bookId, currentUser.Id, shelfIds), ct);

        return result.Status switch
        {
            ReaderFileStatus.Ok => Ok(new { result.ActiveBookId }),
            ReaderFileStatus.NotFound => NotFound(new { errorCode = (int)ApiErrorCode.PublicEditionNotFound }),
            ReaderFileStatus.Conflict => Conflict(new { errorCode = (int)ApiErrorCode.ReadingConflict }),
            ReaderFileStatus.MissingShelf => NotFound(new { errorCode = (int)ApiErrorCode.MissingShelf }),
            _ => BadRequest(new { errorCode = (int)ApiErrorCode.ReadingConflict })
        };
    }

    [HttpPost("/api/reader/completed")]
    public async Task<IActionResult> CreateCompleted(
        [FromBody] Guid bookId, CancellationToken cancellationToken, [FromQuery] Guid[] shelfIds = null)
    {
        var result = await mediator.Send(new CreateCompletedBook(bookId, currentUser.Id, shelfIds), cancellationToken);
        return result.Status == ReaderFileStatus.Ok ? Ok(new
        {
            result.ActiveBookId
        }) : Error(result);
    }

    [HttpPut("/api/reader/{activeBookId:guid}/complete")]
    public async Task<IActionResult> Complete(
        Guid activeBookId, [FromBody] DateTimeOffset expectedUpdate, CancellationToken ct)
    {
        var result = await mediator.Send(new CompleteReading(activeBookId, currentUser.Id, expectedUpdate), ct);

        return result.Status switch
        {
            ReaderFileStatus.Ok => NoContent(),
            ReaderFileStatus.NotFound => NotFound(new { errorCode = (int)ApiErrorCode.PaperBookNotFound }),
            ReaderFileStatus.Conflict => Conflict(new { errorCode = (int)ApiErrorCode.ReadingProgressConflict }),
            _ => throw new InvalidOperationException("Unexpected reading progress result.")
        };
    }

    [HttpPost]
    [RequestSizeLimit(ReaderFileValidation.MaxBytes + 65536)]
    public async Task<IActionResult> Upload(
        Guid activeBookId, IFormFile file, CancellationToken cancellationToken, [FromQuery] bool createOnly = false)
    {
        var result = await mediator.Send(new UploadReaderFile(activeBookId, currentUser.Id, ToUpload(file), createOnly),
            cancellationToken);
        return result.Status == ReaderFileStatus.Ok
            ? Ok(new
            {
                result.File.Version,
                result.File.FileName,
                result.File.TotalNumberPages
            })
            : Error(result);
    }

    [HttpGet]
    public async Task<IActionResult> Download(Guid activeBookId, CancellationToken cancellationToken,
        [FromQuery] Guid? version = null)
    {
        (int Offset, int Count)? range = null;
        if (Request != null && !Request.Headers.ContainsKey(HeaderNames.IfRange) &&
            RangeHeaderValue.TryParse(Request.Headers.Range.ToString(), out var header) &&
            header.Unit.Equals("bytes", StringComparison.OrdinalIgnoreCase) && header.Ranges.Count == 1 &&
            header.Ranges.Single() is { From: long start } item)
        {
            const int limit = ReaderFileValidation.MaxBytes;
            var offset = (int)Math.Min(start, limit);
            var end = (int)Math.Min(item.To ?? limit, limit);
            range = (offset, end - offset + 1);
        }

        var result = await mediator.Send(new DownloadReaderFile(activeBookId, currentUser.Id, version, range),
            cancellationToken);
        if (result.Status != ReaderFileStatus.Ok)
            return Error(result);

        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.AcceptRanges = "bytes";
        if (range is { } slice && result.File.FileLength is int length)
        {
            Response.Headers.AccessControlExposeHeaders = "Content-Range";
            if (slice.Offset >= length)
            {
                Response.Headers.ContentRange = $"bytes */{length}";

                return StatusCode(StatusCodes.Status416RangeNotSatisfiable);
            }

            Response.StatusCode = StatusCodes.Status206PartialContent;
            Response.Headers.ContentRange =
                $"bytes {slice.Offset}-{slice.Offset + result.File.Content.Length - 1}/{length}";
        }

        return File(result.File.Content, "application/octet-stream", result.File.FileName);
    }

    [HttpDelete]
    public async Task<IActionResult> Delete(Guid activeBookId, [FromQuery] Guid? version,
        CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new DeleteReaderFile(activeBookId, currentUser.Id, version),
            cancellationToken);
        return result.Status == ReaderFileStatus.Ok ? NoContent() : Error(result);
    }

    private static ReaderUpload ToUpload(IFormFile file) => file == null ? null : new(file.FileName, file.Length,
        file.OpenReadStream);

    private IActionResult Error(ReaderFileResult result) => result.Status switch
    {
        ReaderFileStatus.NotFound => NotFound(),
        ReaderFileStatus.MissingShelf => NotFound(new { errorCode = (int)ApiErrorCode.MissingShelf }),
        ReaderFileStatus.Invalid when result.Errors != null => BadRequest(result.Errors),
        ReaderFileStatus.Invalid when result.Message != null => BadRequest(result.Message),
        ReaderFileStatus.Invalid => BadRequest(),
        ReaderFileStatus.Conflict when result.Message != null => Conflict(result.Message),
        ReaderFileStatus.Conflict => Conflict(),
        _ => throw new InvalidOperationException("Unexpected reader file result.")
    };
}
