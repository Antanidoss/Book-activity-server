using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Reflection;

namespace BookActivity.Common.Test;

public class BaseTest
{
    protected CurrentUser _currentUser;
    private ServiceProvider _serviceProvider;
    private bool _postgresCreated;

    [SetUp]
    public async Task SetUp()
    {
        _serviceProvider = null;
        _currentUser = null;
        _postgresCreated = false;
        var fresh = TestContext.CurrentContext.Test.AllCategories().Contains("FreshDatabase");
        var configuration = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json")
            .AddEnvironmentVariables()
            .Build();
        var connection = fresh ? null : configuration.GetConnectionString("FastPostgres");
        var postgres = new NpgsqlConnectionStringBuilder(connection ?? configuration.GetConnectionString("PostgresSQL"))
        {
            Database = $"BookActivityTest_{Guid.NewGuid():N}",
            // Reuse connections within a clone to avoid exhausting local TCP ports on parallel runs.
            Pooling = !fresh
        };
        configuration["ConnectionStrings:PostgresSQL"] = postgres.ConnectionString;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblies(Assembly.GetExecutingAssembly()));
        new Domain.ModuleConfiguration().ConfigureDI(services, configuration);
        new Infrastructure.ModuleConfiguration().ConfigureDI(services, configuration);
        new Infrastructure.Data.ModuleConfiguration().ConfigureDI(services, configuration);
        new Application.ModuleConfiguration().ConfigureDI(services, configuration);
        services.AddScoped(_ => _currentUser);
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();

        using var scope = _serviceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IDbContext>();
        if (fresh)
        {
            if (await dbContext.Database.CanConnectAsync())
                throw new InvalidOperationException("The generated test database already exists.");

            await dbContext.Database.MigrateAsync();
        }
        else
        {
            await TestDatabase.CloneAsync(postgres, _serviceProvider);
        }

        _postgresCreated = true;
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser("Test", "test@example.com");
        var result = await userManager.CreateAsync(user);
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(", ", result.Errors.Select(error => error.Description)));
        _currentUser = new CurrentUser { Id = user.Id, AvatarImage = user.AvatarImage, UserName = user.UserName };
    }

    protected virtual void ConfigureServices(IServiceCollection services)
    {
    }

    protected async Task WithServicesAsync(Func<IServiceProvider, IDbContext, Task> action)
    {
        using var scope = _serviceProvider.CreateScope();
        await action(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<IDbContext>());
    }

    [TearDown]
    public async Task TearDown()
    {
        try
        {
            if (_serviceProvider != null && _postgresCreated)
            {
                using var scope = _serviceProvider.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IDbContext>().Database.EnsureDeletedAsync();
            }
        }
        finally
        {
            if (_serviceProvider != null)
                await _serviceProvider.DisposeAsync();
        }
    }
}
