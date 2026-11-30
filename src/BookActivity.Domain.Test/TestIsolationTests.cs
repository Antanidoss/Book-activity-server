using BookActivity.Common.Test;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace BookActivity.Domain.Test;

public class TestIsolationTests : BaseTest
{
    [Test]
    public async Task UsesIsolatedDatabasesAndNoOuterTransaction()
    {
        await WithServicesAsync((services, context) =>
        {
            Assert.That(services.GetRequiredService<IMongoDatabase>().DatabaseNamespace.DatabaseName,
                Does.StartWith("BookActivityTest_"));
            Assert.That(context.Database.GetDbConnection().Database, Does.StartWith("BookActivityTest_"));
            Assert.That(context.Database.CurrentTransaction, Is.Null);
            return Task.CompletedTask;
        });
    }
}
