using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using HotChocolate.Data;
using HotChocolate.Resolvers;
using HotChocolate.Types;
using HotChocolate;
using System;
using System.Linq;
using BookActivity.Domain.Specifications.AppUserSpecs;
using System.Threading.Tasks;
using MediatR;
using Microsoft.EntityFrameworkCore;
using BookActivity.Shared.Models;
using Microsoft.Extensions.DependencyInjection;
using System.Threading;

namespace BookActivity.Infrastructure.Data.Graphql.Queries
{
    [ExtendObjectType("Query")]
    public class UserQuery
    {
        [UseOffsetPaging(IncludeTotalCount = true, ProviderName = nameof(CatalogPagingProvider))]
        [UseFiltering]
        [UseSorting]
        public async Task<IQueryable<AppUser>> GetUsers([Service] ISender mediator, [Service] IServiceProvider services,
            IResolverContext context, CancellationToken ct,
            string name = null, string completedBook = null, string search = null, ReaderSort? sort = null,
            bool onlyUnfollowed = false)
        {
            var viewer = onlyUnfollowed ? services.GetService<CurrentUser>()?.Id : null;
            var users = await mediator.Send(new SearchUsers(name, completedBook, search, sort, viewer), ct);
            var items = context.Select("items");
            var avatar = items.IsSelected("avatarDataBase64");
            var description = items.IsSelected("description");
            return users.Select(u => new AppUser(null, null)
            {
                Id = u.Id,
                UserName = u.UserName,
                FirstName = u.FirstName,
                LastName = u.LastName,
                AvatarImage = avatar ? u.AvatarImage : null,
                Description = description ? u.Description : null
            });
        }

        public Task<ReaderSection[]> GetReaderPicks([Service] ISender mediator, [Service] IServiceProvider services,
            CancellationToken ct) =>
            services.GetService<CurrentUser>() is { } user
                ? mediator.Send(new GetReaderPicks(user.Id), ct)
                : Task.FromResult(Array.Empty<ReaderSection>());

        public async Task<ReaderPicksPage> GetReaderPicksPage([Service] ISender mediator,
            [Service] IServiceProvider services, IResolverContext context, CancellationToken ct)
        {
            if (services.GetService<CurrentUser>() is not { } user)
            {
                return new ReaderPicksPage([]);
            }

            var items = context.Select("sections").Select("items");
            var categories = context.Select("readers").IsSelected("favoriteCategories")
                || items.Select("reader").IsSelected("favoriteCategories");
            var bookDetails = items.Select("books").Select("book").IsSelected("description", "bookAuthors");
            return new ReaderPicksPage(await mediator.Send(new GetReaderPicks(user.Id, categories, bookDetails), ct));
        }

        [UseOffsetPaging(IncludeTotalCount = true)]
        public Task<IQueryable<AppUser>> GetFollowUsers([Service] ISender mediator, Guid userId, bool followers)
        {
            return mediator.Send(new SearchFollowUsers(userId, followers));
        }

        public AppUser GetUserById([Service] BookActivityContext context, Guid userId)
        {
            return context.Users.Include(u => u.FavoriteCategories).FirstOrDefault(new AppUserByIdSpec(userId));
        }
    }
}
