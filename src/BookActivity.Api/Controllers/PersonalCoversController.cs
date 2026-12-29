using BookActivity.Domain.Commands.Feed;
using BookActivity.Domain.Commands.Shelves;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[ApiController]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route(PersonalBookCover.Route)]
public sealed class PersonalCoversController(ISender sender, CurrentUser user) : ControllerBase
{
    [HttpGet("{version:guid}")]
    public async Task<IActionResult> Get(Guid bookId, Guid version, CancellationToken ct)
    {
        var cover = await sender.Send(new GetPersonalCover(user.Id, bookId, version), ct);
        if (cover == null)
        {
            return NotFound();
        }

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        return File(cover.Data, cover.ContentType);
    }

    [HttpPut]
    [RequestSizeLimit(CreatePost.MaxImageBytes + 65536)]
    public async Task<IActionResult> Put(Guid bookId, IFormFile image, CancellationToken ct) =>
        Result(await sender.Send(new ChangePersonalCover(user.Id, bookId, image), ct));

    [HttpDelete]
    public async Task<IActionResult> Delete(Guid bookId, CancellationToken ct) =>
        Result(await sender.Send(new ChangePersonalCover(user.Id, bookId, null, Remove: true), ct));

    private IActionResult Result(PostError? error) => error switch
    {
        null => NotFound(new { errorCode = (int)ApiErrorCode.RequestedBookMissing }),
        PostError.None => NoContent(),
        _ => BadRequest(new { errorCode = (int)error.Value })
    };
}
