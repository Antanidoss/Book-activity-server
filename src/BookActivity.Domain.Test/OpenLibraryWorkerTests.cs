using System.IO.Compression;
using System.Net;
using System.Text;
using BookActivity.Api;
using BookActivity.Common.Test;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookActivity.Domain.Test;

public class OpenLibraryWorkerTests : BaseTest
{
    [Test]
    public async Task ConcurrentWorkersShareOneScheduledRun()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var handler = new DumpHandler();
            var config = new ConfigurationBuilder().Build();
            var scopes = services.GetRequiredService<IServiceScopeFactory>();
            var factory = new TestClientFactory(handler);
            var first = new OpenLibraryWorker(scopes, config, NullLogger<OpenLibraryWorker>.Instance, factory);
            var second = new OpenLibraryWorker(scopes, config, NullLogger<OpenLibraryWorker>.Instance, factory);
            await Task.WhenAll(first.RunAsync(CancellationToken.None), second.RunAsync(CancellationToken.None));
            Assert.That(handler.Requests, Is.EqualTo(3));
            Assert.That(await ((BookActivityContext)database).Books.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task FailedDownloadDoesNotAdvanceScheduleOrModifyCatalog()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var handler = new DumpHandler { FailWorks = true };
            var config = new ConfigurationBuilder().Build();
            var worker = new OpenLibraryWorker(services.GetRequiredService<IServiceScopeFactory>(), config,
                NullLogger<OpenLibraryWorker>.Instance, new TestClientFactory(handler));
            Assert.ThrowsAsync<HttpRequestException>(() => worker.RunAsync(CancellationToken.None));
            var db = (BookActivityContext)database;
            Assert.That(await db.Books.CountAsync(), Is.Zero);
            Assert.That(await db.OpenLibraryImportStates.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task ImportsOnceAndDoesNotRunAgainBeforeInterval()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var handler = new DumpHandler();
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["OpenLibrary:BooksPerRun"] = "1",
                ["OpenLibrary:IntervalDays"] = "30"
            }).Build();
            var worker = new OpenLibraryWorker(services.GetRequiredService<IServiceScopeFactory>(), config,
                NullLogger<OpenLibraryWorker>.Instance, new TestClientFactory(handler));
            await worker.RunAsync(CancellationToken.None);
            await worker.RunAsync(CancellationToken.None);
            var db = (BookActivityContext)database;
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(1));
            Assert.That(await db.OpenLibraryImportStates.CountAsync(), Is.EqualTo(1));
            Assert.That(handler.Requests, Is.EqualTo(3));
        });
    }

    private sealed class TestClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, false);
    }

    private sealed class DumpHandler : HttpMessageHandler
    {
        public int Requests
        {
            get; private set;
        }
        public bool FailWorks
        {
            get; init;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            if (FailWorks && request.RequestUri!.AbsolutePath.Contains("works"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            var text = request.RequestUri!.AbsolutePath switch
            {
                var path when path.Contains("editions") => "/type/edition\t/books/OL1M\t1\tdate\t{\"title\":\"Русская книга\",\"languages\":[{\"key\":\"/languages/rus\"}],\"works\":[{\"key\":\"/works/OL1W\"}]}\n",
                var path when path.Contains("works") => "/type/work\t/works/OL1W\t1\tdate\t{\"authors\":[{\"author\":{\"key\":\"/authors/OL1A\"}}]}\n",
                _ => "/type/author\t/authors/OL1A\t1\tdate\t{\"name\":\"Иван Иванов\"}\n"
            };
            using var buffer = new MemoryStream();
            using (var gzip = new GZipStream(buffer, CompressionMode.Compress, true))
                gzip.Write(Encoding.UTF8.GetBytes(text));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(buffer.ToArray())
            });
        }
    }
}
