using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using FluentValidation.Results;
using MediatR;
using BookActivity.Shared.Models;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Commands.UserNotificationCommands.RemoveUserNotifications
{
    internal class RemoveUserNotificationsCommandHandler : CommandHandler,
        IRequestHandler<RemoveUserNotificationsCommand, ValidationResult>
    {
        private readonly IDbContext _efContext;
        private readonly CurrentUser _currentUser;

        public RemoveUserNotificationsCommandHandler(IDbContext efContext, CurrentUser currentUser = null)
        {
            _efContext = efContext;
            _currentUser = currentUser;
        }

        public async Task<ValidationResult> Handle(RemoveUserNotificationsCommand request,
            CancellationToken cancellationToken)
        {
            if (_currentUser == null)
            {
                AddError("Authentication required.");
                return ValidationResult;
            }

            var userNotifications = await _efContext.Notifications.Where(n =>
                request.UserNotificationIds.Contains(n.Id)
                    && n.ToUserId == _currentUser.Id).ToListAsync(cancellationToken);
            if (userNotifications.Count != request.UserNotificationIds.Distinct().Count())
            {
                AddError("Notification not found or access denied.");
                return ValidationResult;
            }

            _efContext.Notifications.RemoveRange(userNotifications);

            return await Commit(_efContext);
        }
    }
}
