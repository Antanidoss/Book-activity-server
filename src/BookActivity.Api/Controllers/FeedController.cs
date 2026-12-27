using BookActivity.Domain.Commands.Feed;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/feed")]
public sealed class FeedController(ISender mediator) : ControllerBase
{
    private Guid? ViewerId => (HttpContext?.Items["User"] as CurrentUser)?.Id;

    [HttpGet("guest")]
    [AllowAnonymous]
    public async Task<IActionResult> Guest(
        [FromQuery] DateTime? before, [FromQuery] Guid? afterId, [FromQuery] string afterType,
        CancellationToken ct, [FromQuery] bool avatarUrls = false)
    {
        var request = new GetGuestFeed(before, afterId, afterType, avatarUrls);
        if (!new GetGuestFeedValidation().Validate(request).IsValid)
            return BadRequest();

        return Ok(await mediator.Send(request, ct));
    }

    [HttpGet("memory")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Memory([FromServices] CurrentUser user, CancellationToken ct)
    {
        var memory = await mediator.Send(new GetReadingMemory(user.Id), ct);
        return memory == null ? NoContent() : Ok(memory);
    }

    [HttpPost("list")]
    public async Task<IActionResult> List(FeedInput input, [FromServices] CurrentUser user, CancellationToken ct,
        [FromQuery] bool avatarUrls = false)
    {
        if (!new FeedListInputValidation().Validate(input).IsValid)
            return BadRequest();

        var before = input.Before ?? DateTime.UtcNow;
        var items = await mediator.Send(
            new GetFeed(user.Id, input.Seen, input.Exclude, input.SessionId, before, avatarUrls), ct);
        return Ok(new
        {
            items,
            before
        });
    }

    [HttpGet("posts/{userId:guid}")]
    [AllowAnonymous]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Posts(Guid userId, [FromQuery] DateTime? before, [FromQuery] Guid? afterId,
        CancellationToken ct, [FromQuery] int take = GetPosts.MaxTake, [FromQuery] bool avatarUrls = false)
    {
        var request = new GetPosts(userId, before, afterId, ViewerId, take, avatarUrls);
        if (!new GetPostsValidation().Validate(request).IsValid)
            return BadRequest();

        return Ok(await mediator.Send(request, ct));
    }

    [HttpGet("post/{id:guid}")]
    [AllowAnonymous]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Post(Guid id, CancellationToken ct, [FromQuery] bool avatarUrls = false)
    {
        var post = await mediator.Send(new GetPost(id, ViewerId, avatarUrls), ct);
        return post == null ? NotFound() : Ok(post);
    }

    [HttpGet("avatars/{userId:guid}")]
    [AllowAnonymous]
    public async Task<IActionResult> Avatar(Guid userId, [FromQuery] string v, CancellationToken ct)
    {
        var avatar = await mediator.Send(new GetFeedAvatar(userId, v), ct);
        if (avatar == null)
        {
            Response.Headers.CacheControl = "no-store";
            return NotFound();
        }

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        Response.Headers.CacheControl = "private, no-cache";
        return File(avatar.Data, avatar.ContentType, lastModified: null,
            entityTag: new EntityTagHeaderValue($"\"{v}\""));
    }

    [HttpPost("posts")]
    [RequestSizeLimit((CreatePost.MaxImages + 1) * CreatePost.MaxImageBytes + 256 * 1024)]
    public async Task<IActionResult> Create([FromForm] PostInput input, [FromServices] CurrentUser user, CancellationToken ct)
    {
        var command = new CreatePost(user.Id, input.Title, input.Preview, input.Content, input.BookIds,
            input.Images, input.Cover, input.ExpectedUserId);
        return PostResult(await mediator.Send(command, ct));
    }

    [HttpPut("posts/{id:guid}")]
    [RequestSizeLimit((CreatePost.MaxImages + 1) * CreatePost.MaxImageBytes + 256 * 1024)]
    public async Task<IActionResult> Edit(Guid id, [FromForm] PostInput input, [FromForm] int[] imageOrder,
        [FromForm] bool removeCover, [FromForm] string version, [FromServices] CurrentUser user, CancellationToken ct)
    {
        var draft = new CreatePost(user.Id, input.Title, input.Preview, input.Content, input.BookIds,
            input.Images, input.Cover);
        var result = await mediator.Send(new EditPost(id, draft, imageOrder, removeCover, version), ct);
        return result.HasValue ? PostResult(result.Value) : NotFound();
    }

    [HttpPost("posts/validate-image")]
    [RequestSizeLimit(CreatePost.MaxImageBytes + 65536)]
    public async Task<IActionResult> ValidateImage(IFormFile image, CancellationToken ct) =>
        PostResult(await mediator.Send(new ValidatePostImage(image), ct));

    private IActionResult PostResult(PostError error) =>
        error == PostError.None ? NoContent() : BadRequest(new
        {
            errorCode = (int)error
        });

    [HttpGet("posts/{id:guid}/cover")]
    [HttpGet("posts/{id:guid}/images/{position:int:min(0)}")]
    [AllowAnonymous]
    public async Task<IActionResult> Image(Guid id, [FromRoute] int? position, CancellationToken ct)
    {
        var image = await mediator.Send(new GetPostImage(id, position), ct);
        if (image == null)
            return NotFound();

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        return File(image.Data, image.ContentType);
    }

    [HttpDelete("posts/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, [FromServices] CurrentUser user, CancellationToken ct) =>
        await mediator.Send(new DeletePost(user.Id, id), ct) ? NoContent() : NotFound();

    [HttpGet("posts/{id:guid}/comments")]
    [AllowAnonymous]
    public async Task<IActionResult> Comments(Guid id, [FromQuery] int? skip, [FromQuery] Guid? focus,
        CancellationToken ct, [FromQuery] bool avatarUrls = false)
    {
        if (skip < 0)
        {
            return BadRequest();
        }

        var page = await mediator.Send(new GetPostComments(id, ViewerId, skip ?? 0, focus, avatarUrls), ct);
        // Older clients expect an array when no page is requested.
        return skip.HasValue ? Ok(page) : Ok(page.Items);
    }

    [HttpPost("posts/{id:guid}/comments/{commentId:guid}/like")]
    public async Task<IActionResult> LikeComment(Guid id, Guid commentId, [FromServices] CurrentUser user, CancellationToken ct) =>
        await mediator.Send(new ChangePostCommentLike(id, commentId, user.Id, true), ct) ? NoContent() : NotFound();

    [HttpDelete("posts/{id:guid}/comments/{commentId:guid}/like")]
    public async Task<IActionResult> UnlikeComment(Guid id, Guid commentId, [FromServices] CurrentUser user, CancellationToken ct) =>
        await mediator.Send(new ChangePostCommentLike(id, commentId, user.Id, false), ct) ? NoContent() : NotFound();

    [HttpPost("posts/{id:guid}/comments")]
    public async Task<IActionResult> Comment(Guid id, CommentInput input, [FromServices] CurrentUser user,
        CancellationToken ct)
    {
        var command = new AddPostComment(id, user.Id, input.ParentId, input.Text);
        return await mediator.Send(command, ct) ? Ok(new
        {
            command.Id
        }) : BadRequest();
    }

    [HttpGet("{type}/{id:guid}/like")]
    public async Task<IActionResult> OtherLikeState(string type, Guid id, [FromServices] CurrentUser user, CancellationToken ct) =>
        type == "quote" || type == "review" ? Ok(await mediator.Send(new GetOtherLike(type, id, user.Id), ct)) : NotFound();

    [HttpGet("posts/{id:guid}/like")]
    public async Task<IActionResult> LikeState(Guid id, [FromServices] CurrentUser user, CancellationToken ct) =>
        Ok(await mediator.Send(new GetPostLike(id, user.Id), ct));

    [HttpPost("posts/{id:guid}/like")]
    public async Task<IActionResult> AddLike(Guid id, [FromServices] CurrentUser user, CancellationToken ct) =>
        await mediator.Send(new ChangePostLike(id, user.Id, true), ct) ? NoContent() : NotFound();

    [HttpDelete("posts/{id:guid}/like")]
    public async Task<IActionResult> RemoveLike(Guid id, [FromServices] CurrentUser user, CancellationToken ct) =>
        await mediator.Send(new ChangePostLike(id, user.Id, false), ct) ? NoContent() : NotFound();

    [HttpPost("views")]
    public async Task<IActionResult> Views(ViewInput[] items, [FromServices] CurrentUser user, CancellationToken ct) =>
        await mediator.Send(new MarkFeedViews(user.Id, items), ct) ? NoContent() : BadRequest();
}
