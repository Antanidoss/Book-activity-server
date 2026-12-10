using BookActivity.Domain.Interfaces;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Queries.AppUserQueries;

internal sealed class GetLinkableProvidersQueryHandler(IDbContext db)
    : IRequestHandler<GetLinkableProvidersQuery, string[]>
{
    public async Task<string[]> Handle(GetLinkableProvidersQuery request, CancellationToken cancellationToken)
    {
        var linkedProviders = await db.UserLogins
            .Where(login => login.UserId == request.UserId)
            .Select(login => login.LoginProvider)
            .ToArrayAsync(cancellationToken);

        return request.EnabledProviders.Except(linkedProviders).ToArray();
    }
}
