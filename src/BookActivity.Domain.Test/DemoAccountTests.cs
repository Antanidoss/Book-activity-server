using BookActivity.Common.Test;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Infrastructure.Data.Intefaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;

namespace BookActivity.Domain.Test;

public class DemoAccountTests : BaseTest
{
    private readonly Mock<IHostEnvironment> _environment = new();

    protected override void ConfigureServices(IServiceCollection services)
    {
        new Initialization.ModuleConfiguration().ConfigureDI(services, null);
        services.AddSingleton(_environment.Object);
    }

    [TestCase("Production", true)]
    [TestCase("Development", false)]
    public async Task KnownDemoPasswordsAreNotEnabledImplicitlyOrInProduction(string environment, bool enabled)
    {
        _environment.SetupGet(e => e.EnvironmentName).Returns(environment);
        await WithServicesAsync(async (services, db) =>
        {
            services.GetRequiredService<IConfiguration>()["SeedDemoUsers"] = enabled.ToString();
            await services.GetRequiredService<IDbInitializer>().InitializeAsync((BookActivityContext)db,
                services.GetRequiredService<UserManager<AppUser>>(), services.GetRequiredService<RoleManager<AppRole>>());
            Assert.That(await db.Users.CountAsync(), Is.EqualTo(1));
            Assert.That(await db.Books.AnyAsync(), Is.True);
        });
    }
}
