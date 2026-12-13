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

    [Test]
    public async Task ProductionCreatesOnlyConfiguredAccountsAndDoesNotChangeThemOnRestart()
    {
        _environment.SetupGet(e => e.EnvironmentName).Returns("Production");
        await WithServicesAsync(async (services, db) =>
        {
            var config = services.GetRequiredService<IConfiguration>();
            config["ProductionAccounts:Admin:Email"] = "admin@example.test";
            config["ProductionAccounts:Admin:Password"] = "admin-password-123";
            config["ProductionAccounts:Editorial:Email"] = "editor@example.test";
            config["ProductionAccounts:Editorial:Password"] = "editor-password-123";
            config["SeedDemoUsers"] = "true";
            var initializer = services.GetRequiredService<IDbInitializer>();
            var users = services.GetRequiredService<UserManager<AppUser>>();
            var roles = services.GetRequiredService<RoleManager<AppRole>>();
            await initializer.InitializeAsync((BookActivityContext)db, users, roles);
            var admin = await users.FindByEmailAsync("admin@example.test");
            var editorial = await users.FindByEmailAsync("editor@example.test");
            Assert.That(admin.FirstName, Is.EqualTo("Admin"));
            Assert.That(editorial.FirstName, Is.EqualTo("Редакция"));
            Assert.That(admin.UserName, Does.StartWith("user_"));
            Assert.That(editorial.UserName, Does.StartWith("user_"));
            Assert.That(await users.IsInRoleAsync(admin, "Admin"), Is.True);
            Assert.That(await users.IsInRoleAsync(editorial, "User"), Is.True);
            Assert.That(await users.IsInRoleAsync(editorial, "Admin"), Is.False);
            Assert.That(await db.Books.CountAsync(), Is.Zero);
            Assert.That(await db.Users.CountAsync(), Is.EqualTo(3));
            config["ProductionAccounts:Admin:Password"] = "different-password-123";
            Assert.That((await users.SetUserNameAsync(admin, "renamed_admin")).Succeeded, Is.True);
            Assert.That((await users.SetUserNameAsync(editorial, "renamed_editor")).Succeeded, Is.True);
            await initializer.InitializeAsync((BookActivityContext)db, users, roles);
            Assert.That(admin.UserName, Is.EqualTo("renamed_admin"));
            Assert.That(editorial.UserName, Is.EqualTo("renamed_editor"));
            Assert.That(await users.CheckPasswordAsync(admin, "admin-password-123"), Is.True);
            Assert.That(await db.Users.CountAsync(), Is.EqualTo(3));
        });
    }

    [Test]
    public async Task ProductionRejectsConfiguredEmailOwnedByUserWithoutRequiredRole()
    {
        _environment.SetupGet(e => e.EnvironmentName).Returns("Production");
        await WithServicesAsync(async (services, db) =>
        {
            var config = services.GetRequiredService<IConfiguration>();
            config["ProductionAccounts:Admin:Email"] = "test@example.com";
            config["ProductionAccounts:Admin:Password"] = "admin-password-123";
            config["ProductionAccounts:Editorial:Email"] = "editor@example.test";
            config["ProductionAccounts:Editorial:Password"] = "editor-password-123";
            var initializer = services.GetRequiredService<IDbInitializer>();
            var users = services.GetRequiredService<UserManager<AppUser>>();
            var roles = services.GetRequiredService<RoleManager<AppRole>>();

            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await initializer.InitializeAsync((BookActivityContext)db, users, roles));
            Assert.That(await users.IsInRoleAsync(await users.FindByEmailAsync("test@example.com"), "Admin"), Is.False);
        });
    }

    [Test]
    public async Task ProductionFailureDoesNotLeavePartialAccounts()
    {
        _environment.SetupGet(e => e.EnvironmentName).Returns("Production");
        await WithServicesAsync(async (services, db) =>
        {
            var config = services.GetRequiredService<IConfiguration>();
            config["ProductionAccounts:Admin:Email"] = "admin@example.test";
            config["ProductionAccounts:Admin:Password"] = "admin-password-123";
            config["ProductionAccounts:Editorial:Email"] = "editor@example.test";
            config["ProductionAccounts:Editorial:Password"] = "short";
            var initializer = services.GetRequiredService<IDbInitializer>();
            var users = services.GetRequiredService<UserManager<AppUser>>();
            var roles = services.GetRequiredService<RoleManager<AppRole>>();
            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await initializer.InitializeAsync((BookActivityContext)db, users, roles));
            db.ClearChangeTracker();
            Assert.That(await users.FindByEmailAsync("admin@example.test"), Is.Null);
            Assert.That(await roles.RoleExistsAsync("Admin"), Is.False);
        });
    }

    [Test]
    public async Task DevelopmentInitializationCreatesDiverseDemoActivity()
    {
        _environment.SetupGet(e => e.EnvironmentName).Returns("Development");
        await WithServicesAsync(async (services, db) =>
        {
            services.GetRequiredService<IConfiguration>()["SeedDemoUsers"] = "true";
            await services.GetRequiredService<IDbInitializer>().InitializeAsync((BookActivityContext)db,
                services.GetRequiredService<UserManager<AppUser>>(), services.GetRequiredService<RoleManager<AppRole>>());
            Assert.Multiple(() =>
            {
                Assert.That(db.BookOpinions.Count(), Is.GreaterThanOrEqualTo(100));
                Assert.That(db.BookNotes.Count(n => n.IsQuote), Is.GreaterThanOrEqualTo(100));
                Assert.That(db.Posts.Count(), Is.GreaterThanOrEqualTo(100));
                Assert.That(db.Subscriptions.Count(), Is.EqualTo(36));
                Assert.That(db.BookOpinions.Select(o => o.Description).Distinct().Count(), Is.GreaterThan(5));
                Assert.That(db.BookNotes.Where(n => n.IsQuote).Select(n => n.Note).Distinct().Count(), Is.GreaterThan(5));
                Assert.That(db.BookNotes.Where(n => n.IsQuote).All(n => n.Note.StartsWith("[Демо] ")), Is.True);
            });
        });
    }
}
