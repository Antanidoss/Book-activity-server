using BookActivity.Domain.Commands.ReaderNotes;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/reader/{activeBookId:guid}/notes")]
public sealed class ReaderNotesController(ISender mediator, CurrentUser user) : ControllerBase
{
    public sealed record NoteInput(string Text, Guid? FileVersion, string Position, Guid? Version = null);

    [HttpGet]
    public async Task<IActionResult> List(Guid activeBookId, CancellationToken ct)
    {
        var result = await mediator.Send(new ListReaderNotes(activeBookId, user.Id), ct);
        return result.Status == ReaderNoteStatus.NotFound ? NotFound() : Ok(result.Notes);
    }

    [HttpPost]
    public async Task<IActionResult> Create(Guid activeBookId, NoteInput input, CancellationToken ct)
    {
        var result = await mediator.Send(new CreateReaderNote(activeBookId, user.Id, ToInput(input)), ct);
        return result.Status == ReaderNoteStatus.Ok ? Ok(result.Note) : Error(result.Status);
    }

    [HttpPut("{noteId:guid}")]
    public async Task<IActionResult> Update(Guid activeBookId, Guid noteId, NoteInput input, CancellationToken ct)
    {
        var result = await mediator.Send(new UpdateReaderNote(activeBookId, user.Id, noteId, ToInput(input)), ct);
        return result.Status == ReaderNoteStatus.Ok ? NoContent() : Error(result.Status);
    }

    [HttpDelete("{noteId:guid}")]
    public async Task<IActionResult> Delete(Guid activeBookId, Guid noteId, [FromQuery] Guid? version, CancellationToken ct)
    {
        var result = await mediator.Send(new DeleteReaderNote(activeBookId, user.Id, noteId, version), ct);
        return result.Status == ReaderNoteStatus.Ok ? NoContent() : Error(result.Status);
    }

    private static ReaderNoteInput ToInput(NoteInput input) => input == null ? null : new(input.Text, input.FileVersion, input.Position, input.Version);

    private IActionResult Error(ReaderNoteStatus status) => status switch
    {
        ReaderNoteStatus.NotFound => NotFound(),
        ReaderNoteStatus.Invalid => BadRequest(),
        ReaderNoteStatus.InvalidContent => BadRequest(new { errorCode = 4005 }),
        ReaderNoteStatus.Conflict => Conflict(),
        _ => throw new InvalidOperationException("Unexpected reader note result.")
    };
}
