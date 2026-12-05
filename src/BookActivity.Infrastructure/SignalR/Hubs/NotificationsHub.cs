using BookActivity.Domain.Interfaces.Hubs;
using BookActivity.Domain.Models.SendNotificationModels;
using Microsoft.AspNetCore.SignalR;
using Newtonsoft.Json;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using BookActivity.Domain.Models;

namespace BookActivity.Infrastructure.SignalR.Hubs
{
    [Authorize]
    internal sealed class NotificationsHub : Hub, INotificationsHub
    {
        private readonly IHubContext<NotificationsHub> _context;
        private readonly IServiceScopeFactory _scopes;
        private readonly IdentityOptions _identityOptions;

        public NotificationsHub(
            IHubContext<NotificationsHub> context, IServiceScopeFactory scopes,
                IOptions<IdentityOptions> identityOptions)
        {
            _context = context;
            _scopes = scopes;
            _identityOptions = identityOptions.Value;
        }

        public override async Task OnConnectedAsync()
        {
            var stamp = Context.User.FindFirst(_identityOptions.ClaimsIdentity.SecurityStampClaimType)?.Value;
            if (stamp == null || Context.UserIdentifier == null)
            {
                Context.Abort();
                return;
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, $"{Context.UserIdentifier}:{stamp}");
            await base.OnConnectedAsync();
        }

        async Task INotificationsHub.SendAsync(NotificationModel notificationInfo)
        {
            using var scope = _scopes.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await users.FindByIdAsync(notificationInfo.ToUserId.ToString());
            if (user == null || await users.IsLockedOutAsync(user))
                return;
            // A revoked session's existing socket must no longer receive private notifications.
            var stamp = await users.GetSecurityStampAsync(user);
            await _context.Clients
                .Group($"{user.Id}:{stamp}")
                .SendAsync("GetNotification", JsonConvert.SerializeObject(notificationInfo));
        }
    }
}
