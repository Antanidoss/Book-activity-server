using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BookActivity.Domain.Test;

public class IdentityContextTest
{
    [Test]
    public void UserTrackedByDomainContextIsTrackedByIdentityStore()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            ["ConnectionStrings:EventStoreConnection"] = "mongodb://localhost:27017",
            ["ConnectionStrings:PostgresSQL"] = "Host=localhost;Database=test;Username=test;Password=test",
            ["DbProvider"] = "PostgresSQL",
            ["UseSqlLogs"] = "false"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(Mock.Of<IMediatorHandler>());
        new Infrastructure.Data.ModuleConfiguration().ConfigureDI(services, configuration);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var domainContext = scope.ServiceProvider.GetRequiredService<IDbContext>();
        var store = (UserStore<AppUser, AppRole, BookActivityContext, Guid, IdentityUserClaim<Guid>, IdentityUserRole<Guid>, IdentityUserLogin<Guid>, IdentityUserToken<Guid>, IdentityRoleClaim<Guid>, IdentityUserPasskey<Guid>>)scope.ServiceProvider.GetRequiredService<IUserStore<AppUser>>();
        var user = new AppUser("Test", "test@example.com") { Id = Guid.NewGuid() };

        domainContext.Users.Attach(user);

        Assert.That(store.Context.Entry(user).State, Is.EqualTo(EntityState.Unchanged));
    }
}
