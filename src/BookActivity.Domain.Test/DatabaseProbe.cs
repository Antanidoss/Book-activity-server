using BookActivity.Api;
using BookActivity.Infrastructure.Data.EF;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace BookActivity.Domain.Test;

internal sealed class DatabaseProbe(IServiceScopeFactory scopes) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookActivityContext>();
        Assert.That(await db.Database.CanConnectAsync(cancellationToken), Is.True, "Database must exist before outbox starts.");
        Assert.That(await db.Books.AnyAsync(cancellationToken), Is.True, "Initial catalog must be ready before outbox starts.");
        Assert.That(await db.OutboxMessages.CountAsync(cancellationToken), Is.Zero);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
