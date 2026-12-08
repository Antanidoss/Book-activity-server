using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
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
    public async Task CorruptSavedValidatorRestartsDownload()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var directory = Path.Combine(Path.GetTempPath(), $"openlibrary-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            try
            {
                var db = (BookActivityContext)database;
                var connection = db.Database.GetDbConnection();
                var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{connection.DataSource}/{connection.Database}")));
                var partial = Path.Combine(directory, $"{key}-editions.gz.part");
                await File.WriteAllBytesAsync(partial, new byte[] { 1, 2, 3 });
                await File.WriteAllTextAsync(partial + ".etag", "invalid");
                var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["OpenLibrary:CacheDirectory"] = directory
                }).Build();
                var worker = new OpenLibraryWorker(services.GetRequiredService<IServiceScopeFactory>(), config,
                    NullLogger<OpenLibraryWorker>.Instance, new TestClientFactory(new DumpHandler()));
                await worker.RunAsync(CancellationToken.None);
                Assert.That(await db.Books.CountAsync(), Is.EqualTo(1));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        });
    }

    [Test]
    public async Task PartialProgressCountsTowardMonthlyLimit()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var handler = new DumpHandler { PartialBatch = true };
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["OpenLibrary:BooksPerRun"] = "2"
            }).Build();
            var worker = new OpenLibraryWorker(services.GetRequiredService<IServiceScopeFactory>(), config,
                NullLogger<OpenLibraryWorker>.Instance, new TestClientFactory(handler));
            await worker.RunAsync(CancellationToken.None);
            var db = (BookActivityContext)database;
            Assert.That((await db.OpenLibraryImportStates.SingleAsync()).PendingCount, Is.EqualTo(1));
            db.ChangeTracker.Clear();
            await worker.RunAsync(CancellationToken.None);
            Assert.That(await db.Books.CountAsync(), Is.EqualTo(2));
            var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync();
            Assert.That(state.PendingCount, Is.Zero);
            Assert.That(state.LastSuccess, Is.GreaterThan(DateTime.UnixEpoch));
        });
    }

    [Test]
    public async Task RestartsWhenServerDoesNotSupportRanges()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var handler = new DumpHandler { CutFirstStream = true, IgnoreRange = true };
            var worker = new OpenLibraryWorker(services.GetRequiredService<IServiceScopeFactory>(),
                new ConfigurationBuilder().Build(), NullLogger<OpenLibraryWorker>.Instance, new TestClientFactory(handler));
            await worker.RunAsync(CancellationToken.None);
            Assert.That(handler.SawRange, Is.True);
            Assert.That(await ((BookActivityContext)database).Books.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ResumesAfterRetryLimitAndNewRun()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var handler = new DumpHandler { FailFirstThree = true };
            var worker = new OpenLibraryWorker(services.GetRequiredService<IServiceScopeFactory>(),
                new ConfigurationBuilder().Build(), NullLogger<OpenLibraryWorker>.Instance, new TestClientFactory(handler));
            Assert.ThrowsAsync<IOException>(() => worker.RunAsync(CancellationToken.None));
            await worker.RunAsync(CancellationToken.None);
            Assert.That(handler.SawRange, Is.True);
            Assert.That(handler.Requests, Is.EqualTo(6));
            Assert.That(await ((BookActivityContext)database).Books.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ContinuesAfterAFullBatchOfIncompleteCandidates()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var handler = new DumpHandler { FirstTenMissing = true };
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["OpenLibrary:BooksPerRun"] = "1"
            }).Build();
            var worker = new OpenLibraryWorker(services.GetRequiredService<IServiceScopeFactory>(), config,
                NullLogger<OpenLibraryWorker>.Instance, new TestClientFactory(handler));
            await worker.RunAsync(CancellationToken.None);
            await worker.RunAsync(CancellationToken.None);
            var db = (BookActivityContext)database;
            Assert.That((await db.Books.SingleAsync()).Title, Is.EqualTo("Книга 11"));
            Assert.That((await db.OpenLibraryImportStates.SingleAsync()).LastSuccess, Is.GreaterThan(DateTime.UnixEpoch));
        });
    }

    [Test]
    public async Task IncompleteCandidatesDoNotPostponeRetryForAMonth()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var handler = new DumpHandler { MissingWorks = true };
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["OpenLibrary:BooksPerRun"] = "1"
            }).Build();
            var worker = new OpenLibraryWorker(services.GetRequiredService<IServiceScopeFactory>(), config,
                NullLogger<OpenLibraryWorker>.Instance, new TestClientFactory(handler));
            await worker.RunAsync(CancellationToken.None);
            await worker.RunAsync(CancellationToken.None);
            var db = (BookActivityContext)database;
            Assert.That((await db.OpenLibraryImportStates.SingleAsync()).LastSuccess, Is.EqualTo(DateTime.UnixEpoch));
            Assert.That(await db.OpenLibrarySkippedWorks.CountAsync(), Is.EqualTo(10));
        });
    }

    [Test]
    public async Task ActiveLeasePreventsAnotherDownload()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var db = (BookActivityContext)database;
            db.OpenLibraryImportStates.Add(new()
            {
                Id = 1,
                LastSuccess = DateTime.UnixEpoch,
                LeaseId = Guid.NewGuid(),
                LeaseUntil = DateTime.UtcNow.AddMinutes(10)
            });
            await db.SaveChangesAsync();
            var handler = new DumpHandler();
            var worker = new OpenLibraryWorker(services.GetRequiredService<IServiceScopeFactory>(),
                new ConfigurationBuilder().Build(), NullLogger<OpenLibraryWorker>.Instance, new TestClientFactory(handler));
            await worker.RunAsync(CancellationToken.None);
            Assert.That(handler.Requests, Is.Zero);
        });
    }

    [Test]
    public async Task ResumesPartiallyDownloadedArchive()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var handler = new DumpHandler { CutFirstStream = true };
            var worker = new OpenLibraryWorker(services.GetRequiredService<IServiceScopeFactory>(),
                new ConfigurationBuilder().Build(), NullLogger<OpenLibraryWorker>.Instance, new TestClientFactory(handler));
            await worker.RunAsync(CancellationToken.None);
            Assert.That(handler.SawRange, Is.True);
            Assert.That(await ((BookActivityContext)database).Books.CountAsync(), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task RetriesWhenDownloadStreamBreaks()
    {
        await WithServicesAsync(async (services, database) =>
        {
            var handler = new DumpHandler { BreakFirstStream = true };
            var worker = new OpenLibraryWorker(services.GetRequiredService<IServiceScopeFactory>(),
                new ConfigurationBuilder().Build(), NullLogger<OpenLibraryWorker>.Instance, new TestClientFactory(handler));
            await worker.RunAsync(CancellationToken.None);
            Assert.That(await ((BookActivityContext)database).Books.CountAsync(), Is.EqualTo(1));
            Assert.That(handler.Requests, Is.EqualTo(4));
        });
    }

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
            var state = await db.OpenLibraryImportStates.SingleAsync();
            Assert.That(state.LastSuccess, Is.EqualTo(DateTime.UnixEpoch));
            Assert.That(state.LeaseId, Is.Null);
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
        private int _requests;
        public int Requests => _requests;
        public bool FailWorks
        {
            get; init;
        }
        public bool BreakFirstStream
        {
            get; init;
        }
        public bool CutFirstStream
        {
            get; init;
        }
        public bool MissingWorks
        {
            get; init;
        }
        public bool FirstTenMissing
        {
            get; init;
        }
        public bool FailFirstThree
        {
            get; init;
        }
        public bool IgnoreRange
        {
            get; init;
        }
        public bool PartialBatch
        {
            get; init;
        }
        public bool SawRange
        {
            get; private set;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref _requests);
            if (FailWorks && request.RequestUri!.AbsolutePath.Contains("works"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            var text = request.RequestUri!.AbsolutePath switch
            {
                var path when path.Contains("editions") => "/type/edition\t/books/OL1M\t1\tdate\t{\"title\":\"Русская книга\",\"languages\":[{\"key\":\"/languages/rus\"}],\"works\":[{\"key\":\"/works/OL1W\"}]}\n",
                var path when path.Contains("works") => "/type/work\t/works/OL1W\t1\tdate\t{\"authors\":[{\"author\":{\"key\":\"/authors/OL1A\"}}]}\n",
                _ => "/type/author\t/authors/OL1A\t1\tdate\t{\"name\":\"Иван Иванов\"}\n"
            };
            if ((MissingWorks || FirstTenMissing || PartialBatch) && request.RequestUri.AbsolutePath.Contains("editions"))
                text = string.Concat(Enumerable.Range(1, PartialBatch ? 21 : FirstTenMissing ? 11 : 10).Select(i =>
                    $"/type/edition\t/books/OL{i}M\t1\tdate\t{{\"title\":\"Книга {i}\",\"languages\":[{{\"key\":\"/languages/rus\"}}],\"works\":[{{\"key\":\"/works/OL{i}W\"}}]}}\n"));
            if (MissingWorks && request.RequestUri.AbsolutePath.Contains("works"))
                text = "";
            if (FirstTenMissing && request.RequestUri.AbsolutePath.Contains("works"))
                text = "/type/work\t/works/OL11W\t1\tdate\t{\"authors\":[{\"author\":{\"key\":\"/authors/OL1A\"}}]}\n";
            if (PartialBatch && request.RequestUri.AbsolutePath.Contains("works"))
                text = string.Concat(new[] { 1, 21 }.Select(i =>
                    $"/type/work\t/works/OL{i}W\t1\tdate\t{{\"authors\":[{{\"author\":{{\"key\":\"/authors/OL1A\"}}}}]}}\n"));
            using var buffer = new MemoryStream();
            using (var gzip = new GZipStream(buffer, CompressionMode.Compress, true))
                gzip.Write(Encoding.UTF8.GetBytes(text));
            var bytes = buffer.ToArray();
            var offset = request.Headers.Range?.Ranges.Single().From;
            if (offset.HasValue && IgnoreRange)
            {
                SawRange = true;
                offset = null;
            }

            if (offset.HasValue)
            {
                SawRange = true;
                HttpContent content = FailFirstThree && Requests <= 3
                    ? new StreamContent(new BrokenStream(bytes[(int)offset.Value..]))
                    : new ByteArrayContent(bytes[(int)offset.Value..]);
                content.Headers.ContentRange = new ContentRangeHeaderValue(offset.Value, bytes.Length - 1, bytes.Length);
                var partial = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
                partial.Headers.ETag = new EntityTagHeaderValue("\"version-1\"");
                return Task.FromResult(partial);
            }

            var result = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = (CutFirstStream || FailFirstThree) && Requests == 1
                    ? new StreamContent(new CutStream(bytes))
                    : BreakFirstStream && Requests == 1
                    ? new StreamContent(new BrokenStream(buffer.ToArray()))
                    : new ByteArrayContent(buffer.ToArray())
            };
            if ((CutFirstStream || FailFirstThree) && Requests == 1)
                result.Headers.ETag = new EntityTagHeaderValue("\"version-1\"");
            return Task.FromResult(result);
        }
    }

    private sealed class BrokenStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(new IOException("Received an unexpected EOF or 0 bytes from the transport stream."));
    }

    private sealed class CutStream(byte[] bytes) : MemoryStream(bytes)
    {
        private bool _read;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_read)
                return ValueTask.FromException<int>(new IOException("Connection interrupted"));
            _read = true;
            return base.ReadAsync(buffer[..Math.Min(buffer.Length, (int)Length / 2)], cancellationToken);
        }
    }
}
