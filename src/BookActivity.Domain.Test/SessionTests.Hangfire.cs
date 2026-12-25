using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using BookActivity.Api;
using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Shared.Constants;
using Hangfire;
using Hangfire.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Moq.Protected;

namespace BookActivity.Domain.Test;

public partial class SessionTests
{
    [Test]
    public async Task OnlyAdminCanTriggerOpenLibraryFromDashboardWithoutMovingSchedule()
    {
        var searches = 0;
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected().Setup<Task<HttpResponseMessage>>("SendAsync",
            ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .Returns(() =>
            {
                Interlocked.Increment(ref searches);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { start = 0, numFound = 0, docs = Array.Empty<object>() })
                });
            });

        await WithApi(async (client, services) =>
        {
            const string page = "/hangfire/recurring";
            const string trigger = page + "/trigger";
            var form = new Dictionary<string, string> { ["jobs[]"] = "open-library-import" };
            Assert.That((await client.GetAsync(page)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await client.PostAsync(trigger, new FormUrlEncodedContent(form))).StatusCode,
                Is.EqualTo(HttpStatusCode.Unauthorized));
            await Login(client);
            Assert.That((await client.GetAsync(page)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await client.PostAsync(trigger, new FormUrlEncodedContent(form))).StatusCode,
                Is.EqualTo(HttpStatusCode.Forbidden));

            using var scope = services.CreateScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AppRole>>();
            var user = await users.FindByIdAsync(_currentUser.Id.ToString());
            await roles.CreateAsync(new AppRole { Name = RoleNamesConstants.Admin });
            await users.AddToRoleAsync(user, RoleNamesConstants.Admin);
            client.DefaultRequestHeaders.Remove("Cookie");
            var session = await Login(client);
            client.DefaultRequestHeaders.Remove("Origin");
            client.DefaultRequestHeaders.Add("Origin", client.BaseAddress.GetLeftPart(UriPartial.Authority));

            using var response = await client.GetAsync(page);
            response.EnsureSuccessStatusCode();
            var html = await response.Content.ReadAsStringAsync();
            Assert.That(html, Does.Contain("open-library-import"));
            Assert.That(html, Does.Contain("/api/hangfire/css"));
            Assert.That(html, Does.Contain("/api/hangfire/js"));
            var cssPath = Regex.Match(html, @"/api/hangfire/css\d+").Value;
            var scriptPath = Regex.Match(html, @"/api/hangfire/js\d+").Value;
            using var css = await client.GetAsync(cssPath["/api".Length..]);
            Assert.That(css.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(css.Content.Headers.ContentType.MediaType, Does.Contain("text/css"));
            using var javascript = await client.GetAsync(scriptPath["/api".Length..]);
            Assert.That(javascript.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var cookie = response.Headers.GetValues("Set-Cookie").Single(x => x.Contains("Antiforgery")).Split(';')[0];
            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.Add("Cookie", session + "; " + cookie);
            using var invalid = await client.PostAsync(trigger, new FormUrlEncodedContent(form));
            Assert.That(invalid.IsSuccessStatusCode, Is.False);

            using var connection = services.GetRequiredService<JobStorage>().GetConnection();
            var registered = connection.GetRecurringJobs().Single();
            Assert.That(registered.Cron, Is.EqualTo(Cron.Daily(5)));
            Assert.That(registered.TimeZoneId, Is.EqualTo(TimeZoneInfo.Utc.Id));
            // Keep the scheduled time outside this test even if the clock crosses the hour.
            services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<OpenLibraryWorker>(registered.Id,
                worker => worker.ExecuteAsync(null, CancellationToken.None), Cron.Yearly(DateTime.UtcNow.AddMonths(1).Month));
            var recurring = connection.GetRecurringJobs().Single();
            var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
            Assert.That(await db.OpenLibraryImportStates.AnyAsync(), Is.False);
            services.GetRequiredService<IBackgroundJobClient>().Enqueue<OpenLibraryWorker>(
                worker => worker.ExecuteAsync(null, CancellationToken.None));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var ct = timeout.Token;
            while (!await db.OpenLibraryImportStates.AnyAsync(s => s.LeaseId == null && s.LastSuccess > DateTime.UnixEpoch, ct))
            {
                await Task.Delay(100, ct);
            }

            var plannedCompletion = (await db.OpenLibraryImportStates.AsNoTracking().SingleAsync(ct)).LastSuccess;
            Assert.That(Volatile.Read(ref searches), Is.EqualTo(1));
            string Meta(string name) => Regex.Match(html, $"name=\"{name}\" content=\"([^\"]+)\"").Groups[1].Value;
            client.DefaultRequestHeaders.Add(Meta("csrf-header"), Meta("csrf-token"));
            using var queued = await client.PostAsync(trigger, new FormUrlEncodedContent(form), ct);
            queued.EnsureSuccessStatusCode();

            var triggered = connection.GetRecurringJobs().Single();
            Assert.That(triggered.Id, Is.EqualTo("open-library-import"));
            Assert.That(triggered.NextExecution, Is.EqualTo(recurring.NextExecution));
            while (connection.GetStateData(triggered.LastJobId)?.Name != "Succeeded")
            {
                await Task.Delay(100, ct);
            }

            Assert.That(Volatile.Read(ref searches), Is.EqualTo(2));
            var state = await db.OpenLibraryImportStates.AsNoTracking().SingleAsync(ct);
            Assert.That(state.LastSuccess, Is.EqualTo(plannedCompletion));
            Assert.That(state.IsManualCycle, Is.Null);
        }, host => host.ConfigureAppConfiguration(config => config.AddInMemoryCollection(
                new Dictionary<string, string>
                {
                    ["OpenLibrary:Enabled"] = "true",
                    ["OpenLibrary:DashboardPathBase"] = "/api"
                }))
            .ConfigureServices(services => services.AddHttpClient("OpenLibrarySearch")
                .ConfigurePrimaryHttpMessageHandler(() => handler.Object)));
    }

    [Test]
    public async Task OpenLibraryImportRunsWhileAuthorNameBackfillIsProcessing()
    {
        var backfillStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBackfill = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected().Setup<Task<HttpResponseMessage>>("SendAsync",
            ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .Returns(async (HttpRequestMessage request, CancellationToken ct) =>
            {
                if (request.RequestUri.AbsolutePath == "/query.json")
                {
                    if (Uri.UnescapeDataString(request.RequestUri.Query).Contains("/type/author"))
                    {
                        backfillStarted.TrySetResult();
                        return await releaseBackfill.Task.WaitAsync(ct);
                    }

                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(Array.Empty<object>())
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        start = 0,
                        numFound = 1,
                        docs = new[] { OpenLibraryImportTests.Document(1, "Импортированная книга") }
                    })
                };
            });

        await WithApi(async (_, services) =>
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var ct = timeout.Token;
            try
            {
                await backfillStarted.Task.WaitAsync(ct);
                services.GetRequiredService<IBackgroundJobClient>().Enqueue<OpenLibraryWorker>(
                    worker => worker.ExecuteAsync(null, CancellationToken.None));
                using var scope = services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
                while (!await db.Books.AnyAsync(book => book.Title == "Импортированная книга", ct))
                {
                    await Task.Delay(100, ct);
                }
            }
            finally
            {
                releaseBackfill.TrySetResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(Array.Empty<object>())
                });
            }
        }, host => host.ConfigureAppConfiguration(config => config.AddInMemoryCollection(
                new Dictionary<string, string> { ["OpenLibrary:Enabled"] = "true" }))
            .ConfigureServices(services =>
            {
                services.Insert(0, ServiceDescriptor.Singleton<IHostedService, SeedBackfillAuthor>());
                services.AddHttpClient("OpenLibrarySearch")
                    .ConfigurePrimaryHttpMessageHandler(() => handler.Object);
            }));
    }

    private sealed class SeedBackfillAuthor(IServiceScopeFactory scopes) : IHostedService
    {
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
            db.Authors.Add(new Author("Jane", "Austen") { OpenLibraryAuthorKey = "/authors/OL99A" });
            await db.SaveChangesAsync(cancellationToken);
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
