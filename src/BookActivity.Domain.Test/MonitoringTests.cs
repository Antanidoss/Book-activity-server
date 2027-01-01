using System.Net;
using System.Net.Sockets;
using BookActivity.Api;
using Serilog;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BookActivity.Domain.Test;

[NonParallelizable]
public class MonitoringTests
{
    [TestCase(true)]
    [TestCase(false)]
    public async Task MetricsAreAvailableOnlyWhenEnabled(bool enabled)
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        var metricsPort = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        using var host = Host.CreateDefaultBuilder().UseSerilog()
            .ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["Monitoring:Enabled"] = enabled.ToString(),
                ["Monitoring:Port"] = metricsPort.ToString(),
                ["ClientAddress"] = "http://localhost:3000",
                ["ConnectionStrings:PostgresSQL"] = "Host=127.0.0.1;Port=1;Database=test;Username=test;Password=test;Timeout=1"
            }))
            .ConfigureWebHostDefaults(w => w.UseStartup<Startup>()
                .UseSetting(WebHostDefaults.ApplicationKey, typeof(Startup).Assembly.FullName)
                .UseUrls("http://127.0.0.1:0", $"http://127.0.0.1:{metricsPort}"))
            .ConfigureServices(services =>
            {
                foreach (var service in services.Where(s => s.ServiceType == typeof(IHostedService) &&
                    (s.ImplementationType?.Name == "DatabaseInitializationService" || s.ImplementationType?.Name == "OutboxWorker" || s.ImplementationType?.Name == "OpenLibraryWorker")).ToArray())
                {
                    services.Remove(service);
                }
            }).Build();
        await host.StartAsync();
        var address = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.Single(a => !a.EndsWith($":{metricsPort}"));
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        await client.GetAsync("/missing?secret=private-value");
        using var publicResponse = await client.GetAsync("/metrics");
        Assert.That(publicResponse.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        using var response = await client.GetAsync($"http://127.0.0.1:{metricsPort}/metrics");
        Assert.That(response.StatusCode, Is.EqualTo(enabled ? HttpStatusCode.OK : HttpStatusCode.NotFound));
        if (enabled)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.That(body, Does.Contain("http_requests_received_total"));
            Assert.That(body, Does.Not.Contain("private-value"));
        }

        await host.StopAsync();
    }
}

