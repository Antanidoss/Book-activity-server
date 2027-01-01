using BookActivity.Domain.Diary;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/diary")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DiaryController(ISender mediator, CurrentUser user) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<DiarySummary>> Get(CancellationToken ct,
        [FromQuery] Guid[] activeBookIds, [FromQuery] bool summary = false)
    {
        var request = new GetDiary(user.Id, summary || activeBookIds.Length > 0 ? activeBookIds : null);
        if (!(await new GetDiaryValidation().ValidateAsync(request, ct)).IsValid)
        {
            return BadRequest();
        }

        return await mediator.Send(request, ct);
    }

    [HttpGet("month")]
    public async Task<ActionResult<ReadingMonth>> Month([FromQuery] DateOnly month, CancellationToken ct)
    {
        var request = new GetReadingMonth(user.Id, month);
        if (!(await new GetReadingMonthValidation().ValidateAsync(request, ct)).IsValid)
        {
            return BadRequest();
        }

        return await mediator.Send(request, ct);
    }

    [HttpPut("time-zone")]
    public async Task<IActionResult> TimeZone([FromBody] string timeZone, CancellationToken ct) =>
        await mediator.Send(new SaveReadingTimeZone(user.Id, timeZone), ct)
            ? NoContent()
            : BadRequest(new
            {
                errorCode = (int)ApiErrorCode.InvalidReadingGoals
            });

    [HttpPut("goals")]
    public async Task<IActionResult> Goals([FromBody] GoalsInput input, CancellationToken ct) =>
        await mediator.Send(new SaveGoals(user.Id, input), ct)
            ? NoContent()
            : BadRequest(new
            {
                errorCode = (int)ApiErrorCode.InvalidReadingGoals
            });

    [HttpPost("{id:guid}/reread")]
    public async Task<IActionResult> Restart(Guid id, [FromBody] int number, CancellationToken ct) =>
        await mediator.Send(new Reread(user.Id, id, number), ct)
            ? NoContent()
            : Conflict(new
            {
                errorCode = (int)ApiErrorCode.ReadingConflict
            });

    [HttpPut("{id:guid}/deadline")]
    public async Task<IActionResult> Deadline(Guid id, [FromBody] DeadlineInput input, CancellationToken ct) =>
        await mediator.Send(new SetDeadline(user.Id, id, input), ct)
            ? NoContent()
            : BadRequest(new
            {
                errorCode = (int)ApiErrorCode.InvalidReadingDeadline
            });
}
