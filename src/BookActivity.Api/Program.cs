using System.Globalization;
using Serilog;
using Serilog.Events;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Api
{
    public class Program
    {
        public static async Task<int> Main(string[] args)
        {
            if (args.FirstOrDefault() == "--migrate")
            {
                if (args.Length != 1)
                {
                    return 1;
                }

                using var host = CreateHostBuilder([]).Build();
                await MigrateAsync(host.Services);
                return 0;
            }

            if (args.FirstOrDefault() == "--seed-demo-activity")
            {
                if (args.Length != 1)
                    return 1;
                try
                {
                    using var host = CreateHostBuilder(Array.Empty<string>()).Build();
                    if (!host.Services.GetRequiredService<IHostEnvironment>().IsDevelopment() ||
                        !host.Services.GetRequiredService<IConfiguration>().GetValue<bool>("SeedDemoUsers"))
                    {
                        Console.Error.WriteLine(
                            "Demo activity is available only in Development with SeedDemoUsers enabled.");
                        return 1;
                    }

                    using var scope = host.Services.CreateScope();
                    await DemoActivitySeeder.AddDemoActivityAsync(
                        scope.ServiceProvider.GetRequiredService<BookActivityContext>());
                    Console.WriteLine("Demo activity populated.");
                    return 0;
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine($"Demo activity seed failed: {exception.Message}");
                    return 1;
                }
            }

            if (args.FirstOrDefault() == "--import-open-library")
            {
                if (args.Length != 3 ||
                    !DateOnly.TryParseExact(args[2], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var day) ||
                    day.Year == 1 || day > DateOnly.FromDateTime(DateTime.UtcNow))
                {
                    Console.Error.WriteLine("Usage: --import-open-library <path.txt.gz> <yyyy-MM-dd>");
                    return 1;
                }

                try
                {
                    using var host = CreateHostBuilder([]).Build();
                    using var scope = host.Services.CreateScope();
                    var context = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
                    var result = await OpenLibraryDumpImporter.ImportAsync(context, args[1], day,
                        CancellationToken.None);
                    Console.WriteLine($"Open Library: {result.Editions} editions scanned, " +
                        $"{result.Editions - result.Candidates} editions skipped, " +
                        $"{result.Candidates} works with Russian editions, " +
                        $"{result.Added} books added, {result.Candidates - result.Added} skipped.");
                    return 0;
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine($"Open Library import failed: {exception.Message}");
                    return 1;
                }
            }

            if (args.FirstOrDefault() == "--import-catalog")
            {
                if (args.Length != 2)
                {
                    Console.Error.WriteLine(
                        "Usage: --import-catalog <directory containing authors.json, categories.json, books.json and covers/>");
                    return 1;
                }

                try
                {
                    using var host = CreateHostBuilder(Array.Empty<string>()).Build();
                    using var scope = host.Services.CreateScope();
                    var context = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
                    var count = await new CatalogImporter().ImportAsync(context, args[1]);
                    Console.WriteLine($"Catalog imported: {count} books added. Existing records preserved.");
                    return 0;
                }
                catch (Exception exception)
                {
                    Console.Error.WriteLine($"Catalog import failed: {exception.Message}");
                    return 1;
                }
            }

            CreateHostBuilder(args).Build().Run();
            return 0;
        }

        public static async Task MigrateAsync(IServiceProvider services)
        {
            using var scope = services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
            await context.Database.MigrateAsync();
            await CatalogPreviews.BackfillAsync(context);
            BackgroundJobs.InstallSchema(services.GetRequiredService<IConfiguration>());
        }

        public static IHostBuilder CreateHostBuilder(string[] args) =>
            Host.CreateDefaultBuilder(args)
                .UseSerilog((context, services, configuration) => configuration
                    .MinimumLevel.Debug()
                    .MinimumLevel.Override("Microsoft", LogEventLevel.Information)
                    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                    .ReadFrom.Configuration(context.Configuration)
                    .ReadFrom.Services(services)
                    .Enrich.FromLogContext()
                    .WriteTo.File("./logs/log-.txt", rollingInterval: RollingInterval.Day)
                    .WriteTo.Console())
                .ConfigureWebHostDefaults(webBuilder =>
                {
                    webBuilder.UseStartup<Startup>();
                });
    }
}
