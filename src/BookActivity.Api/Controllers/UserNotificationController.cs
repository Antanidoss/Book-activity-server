using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Common.Constants;
using AutoMapper;
using BookActivity.Domain.Commands.UserNotificationCommands.RemoveUserNotifications;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Queries.UserNotifications;
using BookActivity.Application.Models.Dto.Read;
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
        private readonly IMapper _mapper;

        public UserNotificationController(IMediatorHandler mediator, IMapper mapper,
            CurrentUser currentUser) : base(currentUser)
        {
            _mediator = mediator;
            _mapper = mapper;
        }

        [HttpGet(ApiConstants.GetUserNotificationsMethod)]
        public async Task<IEnumerable<UserNotificationDto>> GetUserNotificationsAsync()
        {
            var notifications = await _mediator.SendQueryAsync(new GetUserNotificationsQuery(_currentUser.Id));
            return _mapper.Map<IEnumerable<UserNotificationDto>>(notifications);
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
