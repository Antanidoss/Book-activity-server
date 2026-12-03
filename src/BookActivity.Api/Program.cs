using Serilog;
using Serilog.Events;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Initialization;

namespace BookActivity.Api
{
    public class Program
    {
        public static async Task<int> Main(string[] args)
        {
            if (args.FirstOrDefault() == "--import-catalog")
            {
                if (args.Length != 2)
                {
                    Console.Error.WriteLine("Usage: --import-catalog <directory containing authors.json, categories.json, books.json and covers/>");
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
