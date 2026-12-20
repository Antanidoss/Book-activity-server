using BookActivity.Domain.Commands.ReaderFiles;
using BookActivity.Domain.Commands.ReadingTimers;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/reader/timer")]
public sealed class ReadingTimerController(ISender sender, CurrentUser user) : ControllerBase
{
    [HttpGet]
    public Task<IActionResult> Current(CancellationToken ct) =>
        Send(new(user.Id, TimerAction.Current), ct);

    [HttpPost("start/{activeBookId:guid}")]
    public Task<IActionResult> Start(Guid activeBookId, CancellationToken ct) =>
        Send(new(user.Id, TimerAction.Start, activeBookId), ct);

    [HttpPost("activity/{activeBookId:guid}")]
    public async Task<IActionResult> Activity(Guid activeBookId, Guid fileVersion, int readingNumber,
        Guid sessionId, int seconds, CancellationToken ct)
    {
        var command = new RecordReaderActivity(user.Id, activeBookId, fileVersion, readingNumber, sessionId, seconds);
        return ResponseFor(await sender.Send(command, ct));
    }

    [HttpPost("{id:guid}/pause")]
    public Task<IActionResult> Pause(Guid id, int version, CancellationToken ct) =>
        Send(new(user.Id, TimerAction.Pause, SessionId: id, Version: version), ct);

    [HttpPost("{id:guid}/resume")]
    public Task<IActionResult> Resume(Guid id, int version, CancellationToken ct) =>
        Send(new(user.Id, TimerAction.Resume, SessionId: id, Version: version), ct);

    [HttpPost("{id:guid}/cancel")]
    public Task<IActionResult> Cancel(Guid id, int version, CancellationToken ct) =>
        Send(new(user.Id, TimerAction.Cancel, SessionId: id, Version: version), ct);

    [HttpPost("{id:guid}/finish")]
    public Task<IActionResult> Finish(Guid id, int version, CancellationToken ct,
        int? currentPage = null, DateTimeOffset? expectedUpdate = null) =>
        Send(new(user.Id, TimerAction.Finish, SessionId: id, Version: version,
            CurrentPage: currentPage, ExpectedUpdate: expectedUpdate), ct);

    private async Task<IActionResult> Send(ReadingTimer command, CancellationToken ct) =>
        ResponseFor(await sender.Send(command, ct));

    private IActionResult ResponseFor(TimerResult result)
    {
        return result.Status switch
        {
            ReaderFileStatus.Ok => result.Session == null ? NoContent() : Ok(result.Session),
            ReaderFileStatus.Invalid => BadRequest(new { errorCode = (int)ApiErrorCode.InvalidPaperPages }),
            ReaderFileStatus.Conflict => Conflict(new { errorCode = (int)ApiErrorCode.PaperBookConflict }),
            ReaderFileStatus.NotFound => NotFound(new { errorCode = (int)ApiErrorCode.PaperBookNotFound }),
            _ => throw new InvalidOperationException("Unexpected timer result.")
        };
    }
}
