using BookActivity.Common.Test;
using BookActivity.Domain.Commands.AppUserCommands.FavoriteCategories;
using BookActivity.Domain.Models;
using MediatR;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

public class FavoriteCategoriesTests : BaseTest
{
    [Test]
    public async Task SavesReplacesAndClearsCategoriesAndRejectsInvalidSelections()
    {
        await WithServicesAsync(async (services, db) =>
        {
            var categories = new[] { new Category("One"), new Category("Two"), new Category("Three"), new Category("Four") };
            await db.Categories.AddRangeAsync(categories);
            await db.SaveChangesAsync();
            var sender = services.GetRequiredService<ISender>();
            var ids = categories.Select(c => c.Id).ToArray();
            Assert.That(await sender.Send(new SetFavoriteCategories(_currentUser.Id, ids[..3])), Is.True);
            var executor = await services.GetRequiredService<IRequestExecutorProvider>().GetExecutorAsync();
            var response = await executor.ExecuteAsync($"{{ userById(userId: \"{_currentUser.Id}\") {{ favoriteCategories {{ id title }} }} }}");
            Assert.That(response.ToJson(), Does.Contain("One").And.Contain("Two").And.Contain("Three"));
            Assert.That(await sender.Send(new SetFavoriteCategories(_currentUser.Id, ids)), Is.False);
            Assert.That(await sender.Send(new SetFavoriteCategories(_currentUser.Id, new[] { ids[0], ids[0] })), Is.False);
            Assert.That(await sender.Send(new SetFavoriteCategories(_currentUser.Id, new[] { Guid.NewGuid() })), Is.False);
            db.ClearChangeTracker();
            var user = await db.Users.Include(u => u.FavoriteCategories).SingleAsync(u => u.Id == _currentUser.Id);
            Assert.That(user.FavoriteCategories.Select(c => c.Id), Is.EquivalentTo(ids[..3]));
            Assert.That(await sender.Send(new SetFavoriteCategories(_currentUser.Id, new[] { ids[3] })), Is.True);
            db.ClearChangeTracker();
            user = await db.Users.Include(u => u.FavoriteCategories).SingleAsync(u => u.Id == _currentUser.Id);
            Assert.That(user.FavoriteCategories.Select(c => c.Id), Is.EquivalentTo(new[] { ids[3] }));
            Assert.That(await sender.Send(new SetFavoriteCategories(_currentUser.Id, Array.Empty<Guid>())), Is.True);
            db.ClearChangeTracker();
            user = await db.Users.Include(u => u.FavoriteCategories).SingleAsync(u => u.Id == _currentUser.Id);
            Assert.That(user.FavoriteCategories, Is.Empty);
        });
    }
}
