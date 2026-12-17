using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Infrastructure.Data.Reader;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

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
        var result = await mediator.Send(new DownloadReaderFile(activeBookId, currentUser.Id, version),
            cancellationToken);
        if (result.Status != ReaderFileStatus.Ok)
            return Error(result);

        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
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
