using System.Net;
using BookActivity.Api;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Queries;
using BookActivity.Domain.Queries.OcrQueries.GetTextOnImage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Moq;
using Serilog;

namespace BookActivity.Domain.Test;

public class OcrControllerTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task MissingOrEmptyImageReturnsBadRequest(bool emptyFile)
    {
        await WithApi(async (client, mediator) =>
        {
            using var form = new MultipartFormDataContent();
            if (emptyFile)
                form.Add(new ByteArrayContent(Array.Empty<byte>()), "image", "empty.png");

            using var response = await client.PostAsync("/ocr/get", form);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("\"errorCode\":4001"));
            mediator.Verify(m => m.SendQueryAsync(It.IsAny<Query<string>>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    [Test]
    public async Task NonEmptyImageReachesOcrHandler()
    {
        await WithApi(async (client, mediator) =>
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(new byte[] { 1, 2, 3 }), "image", "image.png");

            using var response = await client.PostAsync("/ocr/get", form);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("recognized"));
            mediator.Verify(m => m.SendQueryAsync(It.Is<Query<string>>(q =>
                q is GetTextOnImageQuery && ((GetTextOnImageQuery)q).ImageExtension == ".png" &&
                ((GetTextOnImageQuery)q).ImageContent.SequenceEqual(new byte[] { 1, 2, 3 })), It.IsAny<CancellationToken>()), Times.Once);
        });
    }

    private static async Task WithApi(Func<HttpClient, Mock<IMediatorHandler>, Task> action)
    {
        var mediator = new Mock<IMediatorHandler>();
        mediator.Setup(m => m.SendQueryAsync(It.IsAny<Query<string>>(), It.IsAny<CancellationToken>())).ReturnsAsync("recognized");
        using var host = Host.CreateDefaultBuilder().UseSerilog()
            .ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["ClientAddress"] = "http://localhost:3000",
                ["ConnectionStrings:EventStoreConnection"] = "mongodb://localhost:27017"
            }))
            .ConfigureWebHostDefaults(w => w.UseStartup<Startup>()
                .UseSetting(WebHostDefaults.ApplicationKey, typeof(Startup).Assembly.FullName)
                .UseUrls("http://127.0.0.1:0"))
            .ConfigureServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton(mediator.Object));
                foreach (var service in services.Where(s => s.ServiceType == typeof(IHostedService) &&
                    (s.ImplementationType?.Name == "DatabaseInitializationService" || s.ImplementationType?.Name == "OutboxWorker" || s.ImplementationType?.Name == "OpenLibraryWorker")).ToArray())
                    services.Remove(service);
            }).Build();
        await host.StartAsync();
        try
        {
            var address = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            client.DefaultRequestHeaders.Add("Origin", "http://localhost:3000");
            await action(client, mediator);
        }
        finally
        {
            await host.StopAsync();
        }
    }
}
