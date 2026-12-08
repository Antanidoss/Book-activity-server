using System.Net;
using System.Net.Http.Json;
using BookActivity.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using System.Collections.Concurrent;

namespace BookActivity.Domain.Test;

public class CorsOriginTests
{
    [TestCase("http://localhost:3000/", "http://localhost:3000")]
    [TestCase("http://localhost:80", "http://localhost")]
    public async Task BrowserOriginMatchesConfiguredClientAddress(string configured, string origin)
    {
        var sink = new CapturingSink();
        using var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        var previousLogger = Log.Logger;
        Log.Logger = logger;
        using var host = Host.CreateDefaultBuilder().UseSerilog(logger)
            .ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["ClientAddress"] = configured,
                ["DbProvider"] = "PostgresSQL",
                ["ConnectionStrings:PostgresSQL"] = "Host=127.0.0.1;Port=1;Database=test;Username=test;Password=test;Timeout=1",
                ["ConnectionStrings:EventStoreConnection"] = "mongodb://localhost:27017"
            }))
            .ConfigureWebHostDefaults(w => w.UseStartup<Startup>()
                .UseSetting(WebHostDefaults.ApplicationKey, typeof(Startup).Assembly.FullName)
                .UseUrls("http://127.0.0.1:0"))
            .ConfigureServices(services =>
            {
                foreach (var service in services.Where(s => s.ServiceType == typeof(IHostedService) &&
                    (s.ImplementationType?.Name == "DatabaseInitializationService" || s.ImplementationType?.Name == "OutboxWorker" || s.ImplementationType?.Name == "OpenLibraryWorker")).ToArray())
                    services.Remove(service);
            }).Build();
        try
        {
            await host.StartAsync();
            var address = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            using var preflight = new HttpRequestMessage(HttpMethod.Options, "/user/logout");
            preflight.Headers.Add("Origin", origin);
            preflight.Headers.Add("Access-Control-Request-Method", "POST");
            using var response = await client.SendAsync(preflight);
            Assert.That(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values), Is.True);
            Assert.That(values.Single(), Is.EqualTo(origin));

            using var post = new HttpRequestMessage(HttpMethod.Post, "/no-such-endpoint");
            post.Headers.Add("Origin", origin);
            using var postResponse = await client.SendAsync(post);
            Assert.That(postResponse.StatusCode, Is.Not.EqualTo(HttpStatusCode.Forbidden));

            using var rejected = new HttpRequestMessage(HttpMethod.Post, "/no-such-endpoint?secret=private-value");
            rejected.Headers.Add("Origin", "http://untrusted.example");
            rejected.Headers.Add("Cookie", "session=private-cookie");
            using var rejectedResponse = await client.SendAsync(rejected);
            Assert.That(rejectedResponse.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            var rejectedLog = sink.Events.Single(e => e.Properties.TryGetValue("StatusCode", out var status)
                && status.ToString() == "403" && e.Properties.ContainsKey("TraceId"));
            Assert.That(rejectedLog.Properties.ContainsKey("TraceId"), Is.True);
            Assert.That(rejectedLog.ToString(), Does.Not.Contain("private-value").And.Not.Contain("private-cookie"));

            using var graphRequest = new HttpRequestMessage(HttpMethod.Post, "/graphql");
            graphRequest.Headers.Add("Origin", origin);
            graphRequest.Content = JsonContent.Create(new
            {
                query = "{ bookById(bookId: \"00000000-0000-0000-0000-000000000001\") { id } }"
            });
            using var graphResponse = await client.SendAsync(graphRequest);
            Assert.That(graphResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var graphLog = sink.Events.Single(e => e.Exception != null &&
                e.MessageTemplate.Text.StartsWith("GraphQL execution failed"));
            var graphRequestLog = sink.Events.Single(e => e.Properties.TryGetValue("RequestPath", out var path)
                && path.ToString() == "\"/graphql\"" && e.MessageTemplate.Text.StartsWith("HTTP {RequestMethod}"));
            Assert.That(graphLog.Properties["TraceId"].ToString(), Is.EqualTo(graphRequestLog.Properties["TraceId"].ToString()));
        }
        finally
        {
            await host.StopAsync();
            Log.Logger = previousLogger;
        }
    }

    private sealed class CapturingSink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
    }
}
