using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Attributes;
using BookActivity.Api.Common.Constants;
using AutoMapper;
using BookActivity.Domain.Commands.UserNotificationCommands.RemoveUserNotifications;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Queries.UserNotifications;
using BookActivity.Application.Models.Dto.Read;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Mvc;
using BookActivity.Api.Common.Extansions;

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

        [HttpDelete(ApiConstants.RemoveUserNotificationsMethod)]
        public async Task<IActionResult> RemoveUserNotifications(Guid notificationId)
        {
            return (await _mediator.SendCommandAsync(
                new RemoveUserNotificationsCommand(notificationId))).ToActionResult();
        }
    }
}
