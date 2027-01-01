using BookActivity.Common.Test;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Test;

public class TestIsolationTests : BaseTest
{
    [Test]
    public async Task UsesIsolatedDatabasesAndNoOuterTransaction()
    {
        await WithServicesAsync(async (services, context) =>
        {
            Assert.That(context.Database.GetDbConnection().Database, Does.StartWith("BookActivityTest_"));
            Assert.That(context.Database.CurrentTransaction, Is.Null);
            Assert.That(await context.Database.GetPendingMigrationsAsync(), Is.Empty);
            Assert.That(await context.Users.CountAsync(), Is.EqualTo(1));
            Assert.That(await context.Users.AnyAsync(user => user.Id == _currentUser.Id), Is.True);
        });
    }
}
