using BookActivity.Api;
using BookActivity.Domain.Models;
using Hangfire;
using Hangfire.Storage;
using Microsoft.AspNetCore.DataProtection;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace BookActivity.Domain.Test;

[NonParallelizable]
public class StartupDatabaseTests
{
    [Test]
    public async Task ProductionCanWriteAndProcessJobsWithoutSchemaPrivileges()
    {
        var config = new ConfigurationBuilder().AddJsonFile("appsettings.json").AddEnvironmentVariables().Build();
        var owner = new NpgsqlConnectionStringBuilder(config.GetConnectionString("PostgresSQL"))
        {
            Database = $"BookActivityStartupTest_{Guid.NewGuid():N}",
            Pooling = false
        };
        var role = $"api_{Guid.NewGuid():N}";
        var runtime = new NpgsqlConnectionStringBuilder(owner.ConnectionString)
        {
            Username = role,
            Password = Guid.NewGuid().ToString("N")
        };
        IHost BuildHost(string connection) => Program.CreateHostBuilder([]).UseEnvironment("Production")
            .ConfigureAppConfiguration((_, settings) => settings.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["ConnectionStrings:PostgresSQL"] = connection,
                ["OpenLibrary:Enabled"] = "true",
                ["OpenAI:ApiKey"] = "fake",
                ["GoogleBooks:ApiKey"] = "fake",
                ["ProductionAccounts:Admin:Email"] = "admin@example.test",
                ["ProductionAccounts:Admin:Password"] = "admin-password-123",
                ["ProductionAccounts:Editorial:Email"] = "editor@example.test",
                ["ProductionAccounts:Editorial:Password"] = "editor-password-123",
                ["urls"] = "http://127.0.0.1:0"
            })).Build();

        using var migration = BuildHost(owner.ConnectionString);
        using var scope = migration.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
        try
        {
            await Program.MigrateAsync(migration.Services);
            await using (var admin = new NpgsqlConnection(owner.ConnectionString))
            {
                await admin.OpenAsync();
                var grants = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "grant-api.sql"));
                await using var command = admin.CreateCommand();
                command.CommandText = $"CREATE ROLE {role} LOGIN PASSWORD '{runtime.Password}';" +
                    grants.Replace("book_activity_api", role);
                await command.ExecuteNonQueryAsync();
            }

            using var api = BuildHost(runtime.ConnectionString);
            await api.StartAsync();
            Assert.That(await db.Users.CountAsync(), Is.EqualTo(2));
            using (var apiScope = api.Services.CreateScope())
            {
                var runtimeDb = apiScope.ServiceProvider.GetRequiredService<BookActivityContext>();
                runtimeDb.GoalCompletions.Add(new GoalCompletion
                {
                    UserId = await runtimeDb.Users.Select(u => u.Id).FirstAsync(),
                    Kind = GoalCompletion.Minutes,
                    PeriodStart = DateOnly.FromDateTime(DateTime.UtcNow),
                    Target = 5
                });
                await runtimeDb.SaveChangesAsync();
                Assert.That(await runtimeDb.GoalCompletions.CountAsync(), Is.EqualTo(1));
                Assert.That(await runtimeDb.PersonalBookCovers.AnyAsync(), Is.False);
            }

            api.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("test").Protect("value");
            Assert.That(await db.DataProtectionKeys.AnyAsync(), Is.True);
            using var jobs = api.Services.GetRequiredService<JobStorage>().GetConnection();
            Assert.That(jobs.GetRecurringJobs().Select(job => job.Id),
                Is.EquivalentTo(new[] { "open-library-import", "book-dna", "google-books-covers" }));
            var id = api.Services.GetRequiredService<IBackgroundJobClient>().Enqueue(() => Console.WriteLine("OK"));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            while (jobs.GetStateData(id)?.Name != "Succeeded")
            {
                await Task.Delay(100, timeout.Token);
            }

            var backfill = jobs.GetAllEntriesFromHash("author-names-ru-v1");
            Assert.That(backfill, Is.Not.Null);
            Assert.That(backfill["cursor"], Is.EqualTo("done"));

            await api.StopAsync();
            await using var restricted = new NpgsqlConnection(runtime.ConnectionString);
            await restricted.OpenAsync();
            await using (var dna = new NpgsqlCommand("""
                SELECT "BookId", "AnalysisVersion", "TagKeys", "GenreKeys", "StyleGroups", "StyleScores", "Formats"
                FROM book_analyses LIMIT 0;
                INSERT INTO book_tags ("Key", "Name") VALUES ('test', 'Test');
                SELECT "Name" FROM book_tags LIMIT 0;
                SELECT "ActiveBookId", "StyleRatings" FROM book_impressions LIMIT 0;
                INSERT INTO stories SELECT * FROM stories WHERE false;
                UPDATE stories SET "Version" = 1 WHERE false;
                INSERT INTO story_reads SELECT * FROM story_reads WHERE false;
                UPDATE story_reads SET "Progress" = 1 WHERE false;
                SELECT "UserId" FROM telegram_preferences LIMIT 0;
                UPDATE telegram_preferences SET "Weekly" = false WHERE false;
                DELETE FROM telegram_preferences WHERE false;
                DELETE FROM telegram_logins WHERE false;
                DELETE FROM oauth_logins WHERE false;
                INSERT INTO dna_usage ("Day", "Requests") VALUES (CURRENT_DATE, 0)
                    ON CONFLICT ("Day") DO UPDATE SET "Requests" = dna_usage."Requests";
                """, restricted))
            {
                await dna.ExecuteNonQueryAsync();
            }

            foreach (var sql in new[]
            {
                "CREATE TABLE public.forbidden (id int)", "CREATE TABLE hangfire.forbidden (id int)",
                "DELETE FROM public.\"__EFMigrationsHistory\" WHERE false", "DELETE FROM hangfire.schema WHERE false",
                "DELETE FROM public.data_protection_keys WHERE false", "DELETE FROM public.users WHERE false",
                "DELETE FROM public.user_logins WHERE false",
                "DELETE FROM public.book_tags WHERE false",
                "DELETE FROM public.stories WHERE false",
                "DELETE FROM public.story_reads WHERE false",
                "DELETE FROM public.goal_completions WHERE false",
                "UPDATE public.goal_completions SET \"Target\" = 1 WHERE false",
                "UPDATE public.user_logins SET \"UserId\" = \"UserId\" WHERE false"
            })
            {
                await using var command = new NpgsqlCommand(sql, restricted);
                var error = Assert.ThrowsAsync<PostgresException>(async () => await command.ExecuteNonQueryAsync());
                Assert.That(error.SqlState, Is.EqualTo(PostgresErrorCodes.InsufficientPrivilege));
            }
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
            owner.Database = "postgres";
            await using var admin = new NpgsqlConnection(owner.ConnectionString);
            await admin.OpenAsync();
            await using var command = new NpgsqlCommand($"DROP ROLE IF EXISTS {role}", admin);
            await command.ExecuteNonQueryAsync();
        }
    }

    [Test]
    public async Task ProductionRetriesAccountCreationAfterFailedStartup()
    {
        var configuration = new ConfigurationBuilder().AddJsonFile("appsettings.json").AddEnvironmentVariables().Build();
        var connection = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("PostgresSQL"))
        {
            Database = $"BookActivityStartupTest_{Guid.NewGuid():N}",
            Pooling = false
        };
        var settings = new Dictionary<string, string>
        {
            ["OpenLibrary:Enabled"] = "false",
            ["GoogleBooks:ApiKey"] = "",
            ["ConnectionStrings:PostgresSQL"] = connection.ConnectionString,
            ["ProductionAccounts:Admin:Email"] = "admin@example.test",
            ["ProductionAccounts:Admin:Password"] = "admin-password-123",
            ["ProductionAccounts:Editorial:Email"] = "editor@example.test",
            ["ProductionAccounts:Editorial:Password"] = "short",
            ["urls"] = "http://127.0.0.1:0"
        };
        using var first = Program.CreateHostBuilder(Array.Empty<string>()).UseEnvironment("Production")
            .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings)).Build();
        try
        {
            using (var preparation = first.Services.CreateScope())
            {
                var context = preparation.ServiceProvider.GetRequiredService<BookActivityContext>();
                await context.Database.MigrateAsync("20261218071455_ProfileShelfVisibility");
                using var outdated = Program.CreateHostBuilder([]).UseEnvironment("Production")
                    .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings)).Build();
                Assert.ThrowsAsync<InvalidOperationException>(async () => await outdated.StartAsync());
                Assert.That(await context.Database.GetPendingMigrationsAsync(), Is.Not.Empty);
                await Program.MigrateAsync(first.Services);
            }

            Assert.ThrowsAsync<AggregateException>(async () => await first.StartAsync());
            settings["ProductionAccounts:Editorial:Password"] = "editor-password-123";
            using var second = Program.CreateHostBuilder(Array.Empty<string>()).UseEnvironment("Production")
                .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(settings)).Build();
            await second.StartAsync();
            using var scope = second.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
            Assert.That(await db.Users.CountAsync(), Is.EqualTo(2));
            Assert.That(await db.Books.CountAsync(), Is.Zero);
            await second.StopAsync();
        }
        finally
        {
            using var scope = first.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<BookActivityContext>().Database.EnsureDeletedAsync();
        }
    }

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
            .UseEnvironment("Development")
            .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["OpenLibrary:Enabled"] = "false",
                ["GoogleBooks:ApiKey"] = "",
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
    public async Task CreatesDatabaseBeforeOutboxAndHangfireStart()
    {
        var configuration = new ConfigurationBuilder().AddJsonFile("appsettings.json").AddEnvironmentVariables().Build();
        var connection = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("PostgresSQL"))
        {
            Database = $"BookActivityStartupTest_{Guid.NewGuid():N}",
            Pooling = false
        };
        using var host = Program.CreateHostBuilder(Array.Empty<string>())
            .UseEnvironment("Development")
            .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["OpenLibrary:Enabled"] = "true",
                ["GoogleBooks:ApiKey"] = "",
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
            using var jobs = host.Services.GetRequiredService<JobStorage>().GetConnection();
            Assert.That(jobs.GetRecurringJobs().Single().Id, Is.EqualTo("open-library-import"));
            using (var scope = host.Services.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
                Assert.That(await context.Database.GetAppliedMigrationsAsync(), Is.Not.Empty);
            }

            var protectedValue = host.Services.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("restart-test").Protect("session");
            await host.StopAsync();
            using var secondHost = Program.CreateHostBuilder(Array.Empty<string>())
                .UseEnvironment("Development")
                .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["OpenLibrary:Enabled"] = "false",
                    ["GoogleBooks:ApiKey"] = "",
                    ["ConnectionStrings:PostgresSQL"] = connection.ConnectionString,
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
                Assert.That(await context.DataProtectionKeys.AnyAsync(), Is.True);
                Assert.That(await context.Database.GetPendingMigrationsAsync(), Is.Empty);
            }

            await secondHost.StopAsync();
        }
        finally
        {
            using var scope = host.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<BookActivityContext>().Database.EnsureDeletedAsync();
        }
    }
}
