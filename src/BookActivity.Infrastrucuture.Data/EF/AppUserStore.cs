using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace BookActivity.Infrastructure.Data.EF;

public sealed record RoleMembership(Guid UserId, string[] Roles);

internal sealed class AppUserStore(
    BookActivityContext context, IdentityErrorDescriber describer, IHttpContextAccessor accessor)
    : UserStore<AppUser, AppRole, BookActivityContext, Guid>(context, describer)
{
    public override async Task<IList<string>> GetRolesAsync(AppUser user, CancellationToken cancellationToken = default)
    {
        var roles = await base.GetRolesAsync(user, cancellationToken);
        // Identity also adds role claims from users and roles, which are not memberships.
        accessor.HttpContext?.Features.Set(new RoleMembership(user.Id, roles.ToArray()));
        return roles;
    }
}
