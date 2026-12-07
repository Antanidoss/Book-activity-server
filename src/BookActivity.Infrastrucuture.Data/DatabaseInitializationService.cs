using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BookActivity.Infrastructure.Data;

internal sealed class DatabaseInitializationService(
    IServiceScopeFactory scopes, ILogger<DatabaseInitializationService> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        logger.LogInformation("Database initialization started");
        new ModuleConfiguration().CreateDatabasesIfNotExist(scope);
        logger.LogInformation("Database initialization completed");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
