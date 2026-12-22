using BookActivity.Shared.Extensions;
using Hangfire;
using Hangfire.PostgreSql;
using Npgsql;

namespace BookActivity.Api;

internal static class OpenLibraryJobs
{
    public const string JobId = "open-library-import";
    public const int ImportHourUtc = 5; // 08:00 in Minsk
    public const string DashboardPath = "/hangfire";

    public static void Add(IServiceCollection services, IConfiguration configuration)
    {
        services.AddAntiforgery();
        services.AddHttpContextAccessor();
        services.AddSingleton<OpenLibraryWorker>();
        services.AddScoped<AuthorNameBackfill>();
        services.AddHangfire((provider, options) => options
            .UsePostgreSqlStorage(storage => storage.UseNpgsqlConnection(configuration.GetPostgresSqlConnectionString()),
                new PostgreSqlStorageOptions { PrepareSchemaIfNecessary = false })
            .UseFilter(new DashboardImportTrigger(provider.GetRequiredService<IHttpContextAccessor>())));
        services.AddHangfireServer(options => options.WorkerCount = 1);
    }

    public static void InstallSchema(IConfiguration configuration)
    {
        using var connection = new NpgsqlConnection(configuration.GetPostgresSqlConnectionString());
        connection.Open();
        PostgreSqlObjectsInstaller.Install(connection);
    }

    public static void Configure(IApplicationBuilder app, IConfiguration configuration)
    {
        var environment = app.ApplicationServices.GetRequiredService<IHostEnvironment>();
        if (!environment.IsProduction())
        {
            InstallSchema(configuration);
        }

        app.MapWhen(context => context.Request.Path.StartsWithSegments(DashboardPath), dashboard =>
        {
            dashboard.Use(async (context, next) =>
            {
                var prefix = configuration["OpenLibrary:DashboardPathBase"];
                if (!string.IsNullOrWhiteSpace(prefix))
                {
                    context.Request.PathBase = new PathString(prefix) + context.Request.PathBase;
                }

                await next(context);
            });
            dashboard.UseAuthentication();
            dashboard.UseHangfireDashboard(DashboardPath, new DashboardOptions
            {
                Authorization = [new AdminDashboardAuthorization()]
            });
        });

        var jobs = app.ApplicationServices.GetRequiredService<IRecurringJobManager>();
        jobs.AddOrUpdate<OpenLibraryWorker>(JobId, worker => worker.ExecuteAsync(null, CancellationToken.None),
            Cron.Daily(ImportHourUtc));

        var client = app.ApplicationServices.GetRequiredService<IBackgroundJobClient>();
        AuthorNameBackfill.ScheduleOnce(app.ApplicationServices.GetRequiredService<JobStorage>(), client);
        if (environment.IsDevelopment())
        {
            client.Enqueue<OpenLibraryWorker>(worker => worker.ExecuteAsync(null, CancellationToken.None));
        }
    }
}
