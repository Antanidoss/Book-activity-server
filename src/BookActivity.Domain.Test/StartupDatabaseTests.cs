using BookActivity.Api;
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
    public async Task CreatesDatabaseBeforeOutboxStarts()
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
                ["SeedDemoUsers"] = "false",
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
            await host.StopAsync();
        }
        finally
        {
            using var scope = host.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<BookActivityContext>().Database.EnsureDeletedAsync();
        }
    }

    private sealed class DatabaseProbe(IServiceScopeFactory scopes) : IHostedService
    {
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
            Assert.That(await db.Database.CanConnectAsync(cancellationToken), Is.True, "Database must exist before outbox starts.");
            Assert.That(await db.Books.AnyAsync(cancellationToken), Is.True, "Initial catalog must be ready before outbox starts.");
            Assert.That(await db.OutboxMessages.CountAsync(cancellationToken), Is.Zero);
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
