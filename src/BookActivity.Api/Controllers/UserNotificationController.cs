using Microsoft.AspNetCore.Authorization;
using BookActivity.Api.Attributes;
using BookActivity.Api.Common.Constants;
using BookActivity.Application.Interfaces.Services;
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
        private readonly IUserNotificationService _userNotificationService;

        public UserNotificationController(IUserNotificationService userNotificationService, CurrentUser currentUser) : base(currentUser)
        {
            _userNotificationService = userNotificationService;
        }

        [HttpGet(ApiConstants.GetUserNotificationsMethod)]
        public async Task<IEnumerable<UserNotificationDto>> GetUserNotificationsAsync()
        {
            return await _userNotificationService.GetUserNotificationsAsync(_currentUser.Id);
        }

        [HttpDelete(ApiConstants.RemoveUserNotificationsMethod)]
        public async Task<IActionResult> RemoveUserNotifications(Guid notificationId)
        {
            return (await _userNotificationService.RemoveUserNotifications(notificationId)).ToActionResult();
        }
    }
}
