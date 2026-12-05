using BookActivity.Domain.Commands.Feed;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/feed")]
public sealed class FeedController(ISender mediator) : ControllerBase
{
    public sealed record FeedInput(bool Seen, ViewInput[] Exclude, Guid? SessionId, DateTime? Before);
    public sealed record PostInput(string Content, Guid? BookId, Guid[] BookIds);

    [HttpGet("guest")]
    [AllowAnonymous]
    public async Task<IActionResult> Guest([FromQuery] DateTime? before, [FromQuery] Guid? afterId, [FromQuery] string afterType, CancellationToken ct)
    {
        if (before.HasValue != afterId.HasValue || (before.HasValue && (before.Value.Kind != DateTimeKind.Utc || (afterType != "post" && afterType != "quote" && afterType != "review"))))
            return BadRequest();
        return Ok(await mediator.Send(new GetGuestFeed(before, afterId, afterType), ct));
    }

    [HttpPost("list")]
    public async Task<IActionResult> List(FeedInput input, [FromServices] CurrentUser user, CancellationToken ct)
    {
        if (!input.SessionId.HasValue || input.SessionId == Guid.Empty || input.Exclude?.Length > 200)
            return BadRequest();
        var before = input.Before ?? DateTime.UtcNow;
        if (before.Kind != DateTimeKind.Utc || before > DateTime.UtcNow.AddMinutes(1))
            return BadRequest();
        var items = await mediator.Send(new GetFeed(user.Id, input.Seen, input.Exclude, input.SessionId, before), ct);
        return Ok(new
        {
            items,
            before
        });
    }

    [HttpGet("posts/{userId:guid}")]
    [AllowAnonymous]
    public async Task<IActionResult> Posts(Guid userId, [FromQuery] DateTime? before, [FromQuery] Guid? afterId, CancellationToken ct)
    {
        if (before.HasValue != afterId.HasValue || (before.HasValue && before.Value.Kind != DateTimeKind.Utc))
            return BadRequest();
        return Ok(await mediator.Send(new GetPosts(userId, before, afterId), ct));
    }

    [HttpGet("post/{id:guid}")]
    [AllowAnonymous]
    public async Task<IActionResult> Post(Guid id, CancellationToken ct)
    {
        var post = await mediator.Send(new GetPost(id), ct);
        return post == null ? NotFound() : Ok(post);
    }

    [HttpPost("posts")]
    public async Task<IActionResult> Create(PostInput input, [FromServices] CurrentUser user, CancellationToken ct) =>
        await mediator.Send(new CreatePost(user.Id, input.Content, input.BookId, input.BookIds), ct) ? NoContent() : BadRequest();

    [HttpDelete("posts/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, [FromServices] CurrentUser user, CancellationToken ct) =>
        await mediator.Send(new DeletePost(user.Id, id), ct) ? NoContent() : NotFound();

    [HttpPost("views")]
    public async Task<IActionResult> Views(ViewInput[] items, [FromServices] CurrentUser user, CancellationToken ct) =>
        await mediator.Send(new MarkFeedViews(user.Id, items), ct) ? NoContent() : BadRequest();
}
