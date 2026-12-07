using BookActivity.Api;
using Microsoft.AspNetCore.DataProtection;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace BookActivity.Domain.Test;

public class StartupDatabaseTests
{
    [Test]
    public async Task ExistingUnversionedSchemaIsNotAutomaticallyBaselined()
    {
        var configuration = new ConfigurationBuilder().AddJsonFile("appsettings.json").AddEnvironmentVariables().Build();
        var connection = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("PostgresSQL"))
        {
            Database = $"BookActivityStartupTest_{Guid.NewGuid():N}",
            Pooling = false
        };
        using var host = Program.CreateHostBuilder(Array.Empty<string>())
            .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["ConnectionStrings:PostgresSQL"] = connection.ConnectionString,
                ["urls"] = "http://127.0.0.1:0"
            })).Build();
        using var scope = host.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
        try
        {
            await context.Database.EnsureCreatedAsync();
            await context.Database.ExecuteSqlRawAsync("CREATE TABLE deployment_test_marker (value integer NOT NULL); INSERT INTO deployment_test_marker VALUES (42)");
            Assert.ThrowsAsync<PostgresException>(async () => await host.StartAsync());
            Assert.That(await context.Database.GetAppliedMigrationsAsync(), Is.Empty);
            Assert.That(await context.Database.SqlQueryRaw<int>("SELECT value AS \"Value\" FROM deployment_test_marker").SingleAsync(), Is.EqualTo(42));
        }
        finally
        {
            await context.Database.EnsureDeletedAsync();
        }
    }

    [Test]
    public async Task CreatesDatabaseBeforeOutboxStarts()
    {
        var configuration = new ConfigurationBuilder().AddJsonFile("appsettings.json").AddEnvironmentVariables().Build();
        var connection = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("PostgresSQL"))
        {
            Database = $"BookActivityStartupTest_{Guid.NewGuid():N}",
            Pooling = false
        };
        var keyPath = Path.Combine(Path.GetTempPath(), $"BookActivityKeys_{Guid.NewGuid():N}");
        using var host = Program.CreateHostBuilder(Array.Empty<string>())
            .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["ConnectionStrings:PostgresSQL"] = connection.ConnectionString,
                ["SeedDemoUsers"] = "false",
                ["DataProtectionKeyPath"] = keyPath,
                ["urls"] = "http://127.0.0.1:0"
            }))
            .ConfigureServices(services =>
            {
                var worker = services.Single(s => s.ServiceType == typeof(IHostedService) && s.ImplementationType?.Name == "OutboxWorker");
                services.Insert(services.IndexOf(worker), ServiceDescriptor.Singleton<IHostedService, DatabaseProbe>());
            }).Build();
        try
        {
            await host.StartAsync();
            using (var scope = host.Services.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
                Assert.That(await context.Database.GetAppliedMigrationsAsync(), Is.Not.Empty);
            }

            var protectedValue = host.Services.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("restart-test").Protect("session");
            Assert.That(Directory.GetFiles(keyPath, "*.xml"), Is.Not.Empty);
            await host.StopAsync();
            using var secondHost = Program.CreateHostBuilder(Array.Empty<string>())
                .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["ConnectionStrings:PostgresSQL"] = connection.ConnectionString,
                    ["DataProtectionKeyPath"] = keyPath,
                    ["urls"] = "http://127.0.0.1:0"
                })).Build();
            await secondHost.StartAsync();
            var value = secondHost.Services.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("restart-test").Unprotect(protectedValue);
            Assert.That(value, Is.EqualTo("session"));
            using (var scope = secondHost.Services.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
                Assert.That(await context.Books.CountAsync(), Is.GreaterThan(0));
                Assert.That(await context.Database.GetPendingMigrationsAsync(), Is.Empty);
            }

            await secondHost.StopAsync();
        }
        finally
        {
            using var scope = host.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<BookActivityContext>().Database.EnsureDeletedAsync();
            if (Directory.Exists(keyPath))
                Directory.Delete(keyPath, true);
        }
    }
}
