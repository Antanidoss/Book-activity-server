using BookActivity.Api.Common.Extensions;
using BookActivity.Api.Common.Constants;
using BookActivity.Api.PasswordRecovery;
using BookActivity.Api.Dna;
using BookActivity.Api.Middleware;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using Microsoft.OpenApi;
using Serilog;
using Prometheus;
using System.Reflection;
using System.Threading.RateLimiting;

namespace BookActivity.Api
{
    public class Startup
    {
        private readonly BackgroundJobs backgroundJobs;
        public readonly IConfiguration Configuration;
        public readonly IWebHostEnvironment Environment;

        public Startup(IConfiguration configuration, IWebHostEnvironment env)
        {
            Configuration = configuration;
            Environment = env;
            backgroundJobs = new BackgroundJobs(configuration);
        }

        public void ConfigureServices(IServiceCollection services)
        {
            services.AddControllers();
            services.AddSwaggerGen(c =>
            {
                c.SwaggerDoc("v1", new OpenApiInfo { Title = "BookActivity.Api", Version = "v1" });
            });

            services.AddScoped(s =>
            {
                var httpContextAccessor = s.GetRequiredService<IHttpContextAccessor>();
                var user = httpContextAccessor.HttpContext?.Items["User"];

                return user as CurrentUser;
            });

            services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblies(Assembly.GetExecutingAssembly()));
            services.ConfigureModules(Configuration);
            ExternalAuthentication.Configure(services, Configuration);
            services.AddHttpClient(nameof(PasswordRecoveryMail), client => client.Timeout = TimeSpan.FromSeconds(10))
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
            services.AddSingleton<PasswordRecoveryMail>();
            services.AddSingleton<BookActivity.Domain.Commands.AppUserCommands.EmailVerification.IAccountMail>(
                provider => provider.GetRequiredService<PasswordRecoveryMail>());
            services.AddHostedService(provider => provider.GetRequiredService<PasswordRecoveryMail>());
            services.AddHttpClient<OpenAiBookAnalyzer>(client => client.Timeout = TimeSpan.FromSeconds(60))
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
            services.AddHttpClient(nameof(OpenLibrarySearch))
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                {
                    AutomaticDecompression = System.Net.DecompressionMethods.All
                });

            backgroundJobs.Add(services);

            services.AddCors();
            services.AddSignalR();
            services.AddLogging();
            services.AddEndpointsApiExplorer();
            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.AddPolicy(ApiConstants.AccountRateLimit, AccountLimit);
                options.AddPolicy(ApiConstants.EmailRateLimit, AccountLimit);
                options.AddPolicy(ApiConstants.ReadingStoryRateLimit, AccountLimit);

                static RateLimitPartition<string> AccountLimit(HttpContext context) =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = 10,
                            Window = TimeSpan.FromMinutes(1),
                            QueueLimit = 0
                        });
            });
        }

        public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            if (env.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
                app.UseSwagger();
                app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "BookActivity.Api v1"));
            }

            if (Configuration.GetValue<bool>("Monitoring:Enabled"))
            {
                var metricsPort = Configuration.GetValue<int?>("Monitoring:Port") ?? 9464;
                app.MapWhen(context => context.Connection.LocalPort == metricsPort, metrics =>
                {
                    metrics.UseMetricServer();
                });
            }

            app.UseSerilogRequestLogging(options =>
            {
                options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms; request {TraceId}";
                options.EnrichDiagnosticContext = (diagnostics, context) =>
                    diagnostics.Set("TraceId", context.TraceIdentifier);
            });
            app.UseHttpsRedirection();
            app.UseRouting();
            if (Configuration.GetValue<bool>("Monitoring:Enabled"))
            {
                app.UseHttpMetrics();
            }

            app.UseCors(x => x.WithOrigins(TrustedOriginMiddleware.GetOrigins(Configuration))
                              .AllowAnyMethod()
                              .AllowAnyHeader()
                              .AllowCredentials());

            // The Dashboard validates its own antiforgery tokens on the API origin.
            backgroundJobs.Configure(app);

            app.UseMiddleware<TrustedOriginMiddleware>();
            app.UseRateLimiter();
            // Public covers are identical for every viewer and do not need a session lookup.
            app.UseWhen(context => context.GetEndpoint()?.Metadata.GetMetadata<IRouteNameMetadata>()?.RouteName
                is not (nameof(BookCover) or nameof(BookCover.ThumbnailRoute)), branch => branch.UseAuthentication());
            app.UseAuthorization();
            app.UseMiddleware<CurrentUserMiddleware>();
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllers();
                endpoints.MapGraphQL();
                Infrastructure.ModuleConfiguration.ConfigureSignalREndpoints(endpoints);
            });
        }

    }
}
