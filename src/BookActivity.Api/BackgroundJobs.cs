using BookActivity.Api.Dna;
using BookActivity.Api.Telegram;
using BookActivity.Shared.Extensions;
using Hangfire;
using Hangfire.PostgreSql;
using Npgsql;

namespace BookActivity.Api;

internal sealed class BackgroundJobs(IConfiguration configuration)
{
    private const string ImportJobId = "open-library-import";
    private const string DnaJobId = "book-dna";
    private const string CoverJobId = "google-books-covers";
    public const int ImportHourUtc = 5; // 08:00 in Minsk
    public const string DashboardPath = "/hangfire";

    private readonly bool importEnabled = configuration.GetValue<bool>("OpenLibrary:Enabled");
    private readonly bool dnaEnabled = DnaWorker.DailyLimit(configuration) > 0;
    private readonly bool coversEnabled = GoogleCoverWorker.DailyLimit(configuration) > 0;
    private readonly bool telegramEnabled = TelegramBot.Enabled(configuration);

    public void Add(IServiceCollection services)
    {
        var queues = new List<string>();
        if (importEnabled)
        {
            queues.Add("default");
            services.AddSingleton<OpenLibraryWorker>();
            services.AddScoped<AuthorNameBackfill>();
        }

        if (dnaEnabled)
        {
            queues.Add(DnaWorker.QueueName);
            services.AddScoped<DnaWorker>();
        }

        if (coversEnabled)
        {
            queues.Add(GoogleCoverWorker.QueueName);
            services.AddScoped<GoogleCoverWorker>();
            services.AddHttpClient(nameof(GoogleCoverWorker), client =>
            {
                client.Timeout = TimeSpan.FromSeconds(15);
                client.MaxResponseContentBufferSize = 1024 * 1024;
            }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
                .RedactLoggedHeaders(["X-Goog-Api-Key"]);
        }

        if (telegramEnabled)
        {
            queues.Add(TelegramWorker.QueueName);
            services.AddHttpClient(nameof(TelegramBot), client =>
            {
                client.Timeout = TimeSpan.FromSeconds(30);
                client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
            }).RemoveAllLoggers()
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
            services.AddSingleton<TelegramBot>();
            services.AddHostedService(provider => provider.GetRequiredService<TelegramBot>());
            services.AddScoped<TelegramWorker>();
        }

        if (queues.Count == 0)
        {
            return;
        }

        services.AddAntiforgery();
        services.AddHttpContextAccessor();
        services.AddHangfire((provider, options) => options
            .UsePostgreSqlStorage(storage => storage.UseNpgsqlConnection(configuration.GetPostgresSqlConnectionString()),
                new PostgreSqlStorageOptions { PrepareSchemaIfNecessary = false })
            .UseFilter(new DashboardImportTrigger(provider.GetRequiredService<IHttpContextAccessor>())));
        services.AddHangfireServer(options =>
        {
            options.Queues = queues.ToArray();
            options.WorkerCount = 2;
        });
    }

    public static void InstallSchema(IConfiguration configuration)
    {
        using var connection = new NpgsqlConnection(configuration.GetPostgresSqlConnectionString());
        connection.Open();
        PostgreSqlObjectsInstaller.Install(connection);
    }

    public void Configure(IApplicationBuilder app)
    {
        if (!importEnabled && !dnaEnabled && !coversEnabled && !telegramEnabled)
        {
            return;
        }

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
        TelegramWorker.Schedule(jobs, app.ApplicationServices.GetService<TelegramBot>());

        if (coversEnabled)
        {
            jobs.AddOrUpdate<GoogleCoverWorker>(CoverJobId, worker => worker.ExecuteAsync(CancellationToken.None),
                Cron.Minutely());
        }
        else
        {
            jobs.RemoveIfExists(CoverJobId);
        }

        if (dnaEnabled)
        {
            jobs.AddOrUpdate<DnaWorker>(DnaJobId, worker => worker.ExecuteAsync(CancellationToken.None),
                Cron.Minutely());
        }
        else
        {
            jobs.RemoveIfExists(DnaJobId);
        }

        if (!importEnabled)
        {
            jobs.RemoveIfExists(ImportJobId);
            return;
        }

        jobs.AddOrUpdate<OpenLibraryWorker>(ImportJobId, worker => worker.ExecuteAsync(null, CancellationToken.None),
            Cron.Daily(ImportHourUtc));

        var client = app.ApplicationServices.GetRequiredService<IBackgroundJobClient>();
        AuthorNameBackfill.ScheduleOnce(app.ApplicationServices.GetRequiredService<JobStorage>(), client);
        if (environment.IsDevelopment())
        {
            client.Enqueue<OpenLibraryWorker>(worker => worker.ExecuteAsync(null, CancellationToken.None));
        }
    }
}
