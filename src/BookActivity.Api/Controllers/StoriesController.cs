using BookActivity.Domain.Commands.Stories;
using BookActivity.Shared.Constants;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/stories")]
public sealed class StoriesController(ISender sender) : ControllerBase
{
    private const string AdminRoute = "~/api/admin/stories";
    private const string AdminItemRoute = AdminRoute + "/{id:guid}";

    private Guid? ViewerId => (HttpContext.Items["User"] as CurrentUser)?.Id;

    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> List([FromQuery] bool archive, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return InvalidStory();
        }

        if (archive && ViewerId == null)
        {
            return Unauthorized();
        }

        return Ok(await sender.Send(new GetStories(ViewerId, archive), ct));
    }

    [HttpGet("{id:guid}")]
    [AllowAnonymous]
    public Task<IActionResult> Details(Guid id, CancellationToken ct) => Get(id, false, ct);

    [HttpPost("{id:guid}/events")]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Record(Guid id, [FromBody] StoryEventInput input, [FromServices] CurrentUser user,
        CancellationToken ct)
    {
        if (input == null || !ModelState.IsValid)
        {
            return InvalidStory();
        }

        var result = await sender.Send(new RecordStoryEvent(id, user.Id, input.Event), ct);
        if (result.IsValid)
        {
            return NoContent();
        }

        return result.Errors.Any(e => e.ErrorCode == nameof(ApiErrorCode.StoryNotFound))
            ? MissingStory() : InvalidStory();
    }

    [HttpGet(AdminRoute)]
    [Authorize(Roles = RoleNamesConstants.Admin)]
    public async Task<IActionResult> AdminList(CancellationToken ct) =>
        Ok(await sender.Send(new GetAdminStories(), ct));

    [HttpGet(AdminItemRoute)]
    [Authorize(Roles = RoleNamesConstants.Admin)]
    public Task<IActionResult> AdminDetails(Guid id, CancellationToken ct) => Get(id, true, ct);

    [HttpPut(AdminItemRoute)]
    [Authorize(Roles = RoleNamesConstants.Admin)]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Save(Guid id, [FromBody] StoryInput input, CancellationToken ct)
    {
        if (input == null || !ModelState.IsValid)
        {
            return InvalidStory();
        }

        var result = await sender.Send(new SaveStory(id, input), ct);
        if (result.IsValid)
        {
            return Ok(new
            {
                version = input.Version + 1
            });
        }

        return result.Errors.Any(e => e.ErrorCode == nameof(ApiErrorCode.StoryConflict))
            ? Conflict(new
            {
                errorCode = (int)ApiErrorCode.StoryConflict
            }) : InvalidStory();
    }

    private async Task<IActionResult> Get(Guid id, bool admin, CancellationToken ct)
    {
        var story = await sender.Send(new GetStory(id, admin, ViewerId.HasValue), ct);

        return story == null ? MissingStory() : Ok(story);
    }

    private IActionResult InvalidStory() => BadRequest(new { errorCode = (int)ApiErrorCode.InvalidStory });

    private IActionResult MissingStory() => NotFound(new { errorCode = (int)ApiErrorCode.StoryNotFound });
}
