using BookActivity.Domain.Achievements;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

[Route("api/achievements")]
public sealed class AchievementsController(ISender sender, CurrentUser currentUser = null) : ControllerBase
{
    [HttpGet("{userId:guid}")]
    [AllowAnonymous]
    public async Task<IActionResult> Get(Guid userId, CancellationToken ct)
    {
        var profile = await sender.Send(new GetAchievements(userId), ct);
        return profile == null ? NotFound() : Ok(profile);
    }

    [HttpPut("featured")]
    [Authorize]
    public async Task<IActionResult> SetFeatured([FromBody] FeaturedAchievementsInput input, CancellationToken ct)
    {
        if (currentUser == null)
            return Unauthorized();

        var result = ModelState.IsValid
            ? await sender.Send(new SetFeaturedAchievements(currentUser.Id, input?.Ids), ct)
            : null;
        return result == null
            ? BadRequest(new
            {
                errorCode = (int)ApiErrorCode.InvalidFeaturedAchievements
            })
            : Ok(result);
    }
}
