using BookActivity.Domain.Commands.AppUserCommands.EmailVerification;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using BookActivity.Api.Middleware;
using BookActivity.Domain.Commands.AppUserCommands.PasswordRecovery;
using MediatR;

namespace BookActivity.Api.PasswordRecovery;

public sealed class PasswordRecoveryMail : BackgroundService, IAccountMail
{
    private const int MaxAttempts = 3;
    private const string IdempotencyHeader = "Idempotency-Key";

    private readonly Channel<string> _requests = Channel.CreateBounded<string>(
        new BoundedChannelOptions(128) { SingleReader = true });
    private readonly IServiceScopeFactory _scopes;
    private readonly IHttpClientFactory _clients;
    private readonly ILogger<PasswordRecoveryMail> _logger;
    private readonly string _from;
    private readonly string _key;
    private readonly string _resetUrl;

    public PasswordRecoveryMail(IServiceScopeFactory scopes, IHttpClientFactory clients, IConfiguration configuration,
        ILogger<PasswordRecoveryMail> logger)
    {
        _scopes = scopes;
        _clients = clients;
        _logger = logger;
        _from = configuration["PasswordRecovery:From"]?.Trim();
        _key = configuration["PasswordRecovery:ApiKey"]?.Trim();
        if (string.IsNullOrEmpty(_from) && string.IsNullOrEmpty(_key))
        {
            return;
        }

        if (string.IsNullOrEmpty(_key) || !MailAddress.TryCreate(_from, out _))
        {
            throw new InvalidOperationException("Configure both PasswordRecovery:From and PasswordRecovery:ApiKey.");
        }

        var origin = new Uri(TrustedOriginMiddleware.GetOrigin(configuration));
        if (origin.Scheme != Uri.UriSchemeHttps && !origin.IsLoopback)
        {
            throw new InvalidOperationException("Password recovery requires HTTPS for non-loopback ClientAddress.");
        }

        _resetUrl = new Uri(origin, "/reset-password").AbsoluteUri;
    }

    public bool TryEnqueue(string email) => _resetUrl != null && _requests.Writer.TryWrite(email);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var email in _requests.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await DeliverAsync(email, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // Provider and database exceptions can contain addresses or other private data.
                _logger.LogWarning("Password recovery delivery failed ({FailureType})", exception.GetType().Name);
            }
        }
    }

    private async Task DeliverAsync(string email, CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        var grant = await sender.Send(new IssuePasswordResetLink(email), cancellationToken);
        if (grant == null)
        {
            return;
        }

        var (userId, recipient, token) = grant.Value;
        var link = $"{_resetUrl}#userId={userId:D}&token={Uri.EscapeDataString(token)}";
        await SendAsync(recipient, "Восстановление пароля Book Activity",
            $"Для выбора нового пароля откройте ссылку:\n{link}\n\n" +
            "Если вы не запрашивали восстановление, проигнорируйте письмо.", cancellationToken);
    }

    public Task<bool> SendCodeAsync(string email, string code, bool change, CancellationToken ct) =>
        SendAsync(email, change ? "Смена почты Book Activity" : "Регистрация в Book Activity",
            $"Ваш код подтверждения: {code}\n\nОн действует 10 минут. Никому не сообщайте код. " +
            "Если вы не запрашивали код, проигнорируйте письмо.", ct);

    public Task NotifyChangedAsync(string previousEmail, CancellationToken ct) =>
        SendAsync(previousEmail, "Почта Book Activity изменена",
            "В вашем профиле изменили адрес электронной почты. Если это были не вы, обратитесь в поддержку.", ct);

    private async Task<bool> SendAsync(string recipient, string subject, string text, CancellationToken cancellationToken)
    {
        if (_resetUrl == null)
        {
            return false;
        }

        var body = JsonSerializer.Serialize(new
        {
            from = _from,
            to = new[] { recipient },
            subject,
            text
        });
        using var client = _clients.CreateClient(nameof(PasswordRecoveryMail));
        var key = Guid.NewGuid().ToString("N");
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var delay = TimeSpan.FromSeconds(attempt);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
                request.Headers.Add(IdempotencyHeader, key);
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    return true;
                }

                _logger.LogWarning("Account mail delivery attempt {Attempt} rejected (HTTP {StatusCode})",
                    attempt, (int)response.StatusCode);
                if (response.StatusCode is not (HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests) &&
                    (int)response.StatusCode < 500)
                {
                    return false;
                }

                var retryAfter = response.Headers.RetryAfter;
                var requestedDelay = retryAfter?.Delta ?? retryAfter?.Date - DateTimeOffset.UtcNow;
                if (requestedDelay > TimeSpan.FromSeconds(10))
                {
                    return false;
                }

                if (requestedDelay > delay)
                {
                    delay = requestedDelay.Value;
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
                exception is HttpRequestException or OperationCanceledException)
            {
                _logger.LogWarning("Account mail delivery attempt {Attempt} failed ({FailureType})",
                    attempt, exception.GetType().Name);
            }

            if (attempt < MaxAttempts)
            {
                await Task.Delay(delay, cancellationToken);
            }
        }

        return false;
    }
}
