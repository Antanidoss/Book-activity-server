using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Common.Constants;
using BookActivity.Domain.Commands.UserNotificationCommands.RemoveUserNotifications;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Queries.UserNotifications;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Mvc;
using BookActivity.Api.Common.Extansions;
using MediatR;
using Microsoft.Net.Http.Headers;

namespace BookActivity.Api.Controllers
{
    [Route(ApiConstants.UserNotificationService)]
    [Authorize]
    public class UserNotificationController : BaseController
    {
        private readonly IMediatorHandler _mediator;

        public UserNotificationController(IMediatorHandler mediator, CurrentUser currentUser) : base(currentUser)
        {
            _mediator = mediator;
        }

        [HttpGet(ApiConstants.GetUserNotificationsMethod)]
        public async Task<ActionResult<UserNotification[]>> GetUserNotificationsAsync(
            [FromQuery] int? skip = null, [FromQuery] int? take = null, CancellationToken ct = default)
        {
            if (!ModelState.IsValid || skip < 0 || take is <= 0 or > GetUserNotificationsQuery.PageSize ||
                (skip == null && ModelState.ContainsKey(nameof(skip))) ||
                (take == null && ModelState.ContainsKey(nameof(take))))
            {
                return BadRequest();
            }

            return await _mediator.SendQueryAsync(new GetUserNotificationsQuery(_currentUser.Id, skip, take), ct);
        }

        [HttpGet("{senderId:guid}/avatar")]
        public async Task<IActionResult> Avatar(Guid senderId, [FromServices] ISender sender, CancellationToken ct)
        {
            var avatar = await sender.Send(new GetNotificationAvatar(_currentUser.Id, senderId), ct);
            if (avatar == null)
            {
                return NotFound();
            }

            Response.Headers.XContentTypeOptions = "nosniff";
            Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
            Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
            Response.Headers.CacheControl = "private, no-cache";

            return File(avatar.Data, avatar.ContentType, lastModified: null,
                entityTag: new EntityTagHeaderValue($"\"{avatar.Version}\""));
        }

        [HttpDelete(ApiConstants.RemoveUserNotificationsMethod)]
        public async Task<IActionResult> RemoveUserNotifications(Guid notificationId)
        {
            return (await _mediator.SendCommandAsync(
                new RemoveUserNotificationsCommand(notificationId))).ToActionResult();
        }
    }
}
