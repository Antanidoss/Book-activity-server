using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using BookActivity.Api.PasswordRecovery;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BookActivity.Domain.Test;

internal sealed class RecoveryMailBackchannel(params HttpStatusCode[] statuses) : HttpMessageHandler
{
    private readonly Channel<JsonElement> _messages = Channel.CreateUnbounded<JsonElement>();
    private readonly ConcurrentQueue<HttpStatusCode> _statuses = new(statuses);

    public ConcurrentQueue<string> IdempotencyKeys { get; } = new();

    public void Configure(IWebHostBuilder host)
    {
        host.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
            new Dictionary<string, string>
            {
                ["PasswordRecovery:From"] = "reader@example.test",
                ["PasswordRecovery:ApiKey"] = "test-key"
            }));
        host.ConfigureServices(services => services.AddHttpClient(nameof(PasswordRecoveryMail))
            .ConfigurePrimaryHttpMessageHandler(() => this));
    }

    public async Task<JsonElement> ReadAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return await _messages.Reader.ReadAsync(timeout.Token);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (request.Method != HttpMethod.Post || request.RequestUri.AbsoluteUri != "https://api.resend.com/emails" ||
            request.Headers.Authorization?.ToString() != "Bearer test-key")
        {
            throw new InvalidOperationException("Incorrect email provider request.");
        }

        var message = await request.Content.ReadFromJsonAsync<JsonElement>(token);
        IdempotencyKeys.Enqueue(request.Headers.GetValues("Idempotency-Key").Single());
        await _messages.Writer.WriteAsync(message, token);
        return new HttpResponseMessage(_statuses.TryDequeue(out var status) ? status : HttpStatusCode.OK);
    }
}
