using System.Collections.Concurrent;
using System.Diagnostics;
using BookActivity.Api;
using BookActivity.Domain.Commands.AppUserCommands.EmailVerification;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Serilog;

namespace BookActivity.Domain.Test.Performance;

public sealed class AdRouteLoadTests
{
    private const string ClientOrigin = "https://reader.example.test";

    [Test, Explicit("Uses a dedicated loopback PostgreSQL instance and waits for real account limiter windows.")]
    public async Task RunLocalAdRoute()
    {
        var connection = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = 51002,
            Database = "postgres",
            Username = "postgres",
            Password = Environment.GetEnvironmentVariable("BOOK_ACTIVITY_LOAD_DB_PASSWORD")
                ?? throw new InvalidOperationException("Set BOOK_ACTIVITY_LOAD_DB_PASSWORD for this test.")
        };
        await using var admin = new NpgsqlConnection(connection.ConnectionString);
        await admin.OpenAsync();
        var databaseName = $"ad_route_{Guid.NewGuid():N}";
        await using var create = new NpgsqlCommand($"CREATE DATABASE {databaseName}", admin);
        await create.ExecuteNonQueryAsync();
        try
        {
            connection.Database = databaseName;
            using var host = Host.CreateDefaultBuilder().UseEnvironment("Testing").UseSerilog()
                .ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["ConnectionStrings:PostgresSQL"] = connection.ConnectionString,
                    ["ClientAddress"] = ClientOrigin,
                    ["AdminAddress"] = "",
                    ["UseSqlLogs"] = "false",
                    ["OpenLibrary:Enabled"] = "false",
                    ["Monitoring:Enabled"] = "true"
                }))
                .ConfigureWebHostDefaults(web => web.UseTestServer().UseStartup<Startup>()
                    .ConfigureServices(services => services.AddSingleton<IAccountMail, TestAccountMail>())
                    .UseSetting(WebHostDefaults.ApplicationKey, typeof(Startup).Assembly.FullName))
                .Build();
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await host.StartAsync(deadline.Token);
            try
            {
                using (var client = CreateClient(host))
                {
                    var warmup = new AdRouteMetrics();
                    await AdRouteVisit.RunAsync(client, warmup, "warmup", false, deadline.Token);
                    TestContext.Progress.WriteLine("Read-only warm-up (excluded from stages)");
                    warmup.ReportAndCheck(false);
                }

                foreach (var concurrency in new[] { 1, 4, 8 })
                {
                    if (concurrency > 1)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(62), deadline.Token);
                    }

                    var visitors = concurrency == 1 ? 12 : concurrency * 6;
                    await RunStage(host, concurrency, visitors, deadline.Token);
                }
            }
            finally
            {
                await host.StopAsync();
            }
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {databaseName} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }

    private static HttpClient CreateClient(IHost host)
    {
        var client = host.GetTestClient();
        client.BaseAddress = new Uri("https://localhost");
        client.DefaultRequestHeaders.Add("Origin", ClientOrigin);
        return client;
    }

    private static async Task RunStage(IHost host, int concurrency, int visitors, CancellationToken ct)
    {
        var saved = new ConcurrentBag<(Guid ActiveBookId, Guid BookId, Guid UserId)>();
        var metrics = new AdRouteMetrics();
        var start = Stopwatch.GetTimestamp();
        await Parallel.ForEachAsync(Enumerable.Range(0, visitors), new ParallelOptions
        {
            MaxDegreeOfParallelism = concurrency,
            CancellationToken = ct
        }, async (index, token) =>
        {
            using var client = CreateClient(host);
            var book = await AdRouteVisit.RunAsync(client, metrics, $"visitor_{concurrency}_{index}", index % 6 == 0,
                token, (TestAccountMail)host.Services.GetRequiredService<IAccountMail>());
            if (book.HasValue)
            {
                saved.Add(book.Value);
            }
        });

        var seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
        TestContext.Progress.WriteLine($"concurrency={concurrency} visitors={visitors} seconds={seconds:F2}" +
            $" visits/s={visitors / seconds:F1} first_books={saved.Count}/{visitors / 6}");
        metrics.ReportAndCheck(concurrency == 8);
        Assert.That(saved, Is.Not.Empty);
        if (concurrency < 8)
        {
            Assert.That(saved, Has.Count.EqualTo(visitors / 6));
        }

        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
        foreach (var book in saved)
        {
            Assert.That(await db.ActiveBooks.AnyAsync(b => b.Id == book.ActiveBookId &&
                b.BookId == book.BookId && b.UserId == book.UserId && b.PaperPageCount == 200, ct), Is.True);
        }
    }
}
