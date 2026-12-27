
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Identity;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Queries.AppUserQueries.GetCurrentUser
{
    internal sealed class GetCurrentUserQueryHandler : IRequestHandler<GetCurrentUserQuery, CurrentUser>
    {
        private readonly IDbContext _efContext;
        private readonly UserManager<AppUser> _userManager;

        public GetCurrentUserQueryHandler(IDbContext efContext, UserManager<AppUser> userManager)
        {
            _efContext = efContext;
            _userManager = userManager;
        }

        public async Task<CurrentUser> Handle(GetCurrentUserQuery request, CancellationToken cancellationToken)
        {
            var user = await _efContext.Users.FindAsync([request.UserId], cancellationToken)
                ?? throw new System.InvalidOperationException("Current user no longer exists.");
            var currentUser = new CurrentUser
            {
                Id = user.Id,
                Email = user.Email,
                HasPassword = await _userManager.HasPasswordAsync(user),
                IsDemo = user.IsDemo,
                AvatarImage = user.AvatarImage,
                UserName = user.UserName,
                Roles = request.Roles ?? (await _userManager.GetRolesAsync(user)).ToArray()
            };

            return currentUser;
        }
    }
}
