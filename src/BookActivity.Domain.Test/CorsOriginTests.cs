using System.Net;
using BookActivity.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace BookActivity.Domain.Test;

public class CorsOriginTests
{
    [TestCase("http://localhost:3000/", "http://localhost:3000")]
    [TestCase("http://localhost:80", "http://localhost")]
    public async Task BrowserOriginMatchesConfiguredClientAddress(string configured, string origin)
    {
        using var host = Host.CreateDefaultBuilder().UseSerilog()
            .ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["ClientAddress"] = configured,
                ["ConnectionStrings:EventStoreConnection"] = "mongodb://localhost:27017"
            }))
            .ConfigureWebHostDefaults(w => w.UseStartup<Startup>()
                .UseSetting(WebHostDefaults.ApplicationKey, typeof(Startup).Assembly.FullName)
                .UseUrls("http://127.0.0.1:0"))
            .ConfigureServices(services =>
            {
                foreach (var service in services.Where(s => s.ServiceType == typeof(IHostedService) &&
                    (s.ImplementationType?.Name == "DatabaseInitializationService" || s.ImplementationType?.Name == "OutboxWorker")).ToArray())
                    services.Remove(service);
            }).Build();
        await host.StartAsync();
        try
        {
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

            using var rejected = new HttpRequestMessage(HttpMethod.Post, "/no-such-endpoint");
            rejected.Headers.Add("Origin", "http://untrusted.example");
            using var rejectedResponse = await client.SendAsync(rejected);
            Assert.That(rejectedResponse.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        }
        finally
        {
            await host.StopAsync();
        }
    }
}
