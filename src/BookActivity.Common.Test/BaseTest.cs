using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Driver;
using Npgsql;
using System.Reflection;

namespace BookActivity.Common.Test;

public class BaseTest
{
    protected CurrentUser _currentUser;
    private ServiceProvider _serviceProvider;
    private MongoClient _mongoClient;
    private string _databaseName;
    private bool _postgresCreated;

    [SetUp]
    public async Task SetUp()
    {
        _serviceProvider = null;
        _mongoClient = null;
        _currentUser = null;
        _postgresCreated = false;
        _databaseName = $"BookActivityTest_{Guid.NewGuid():N}";
        var configuration = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json")
            .AddEnvironmentVariables()
            .Build();
        var postgres = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("PostgresSQL"))
        {
            Database = _databaseName,
            Pooling = false
        };
        configuration["ConnectionStrings:PostgresSQL"] = postgres.ConnectionString;
        configuration["DbProvider"] = "PostgresSQL";
        _mongoClient = new MongoClient(configuration.GetConnectionString("EventStoreConnection"));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblies(Assembly.GetExecutingAssembly()));
        new Domain.ModuleConfiguration().ConfigureDI(services, configuration);
        new Infrastructure.ModuleConfiguration().ConfigureDI(services, configuration);
        new Infrastructure.Data.ModuleConfiguration().ConfigureDI(services, configuration);
        new Application.ModuleConfiguration().ConfigureDI(services, configuration);
        services.Replace(ServiceDescriptor.Singleton<IMongoDatabase>(_mongoClient.GetDatabase(_databaseName)));
        services.AddScoped(_ => _currentUser);
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();

        using var scope = _serviceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IDbContext>();
        _postgresCreated = await dbContext.Database.EnsureCreatedAsync();
        if (!_postgresCreated)
            throw new InvalidOperationException("The generated test database already exists.");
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
            try
            {
                if (_mongoClient != null && _databaseName != null)
                    await _mongoClient.DropDatabaseAsync(_databaseName);
            }
            finally
            {
                _mongoClient?.Dispose();
                if (_serviceProvider != null)
                    await _serviceProvider.DisposeAsync();
            }
        }
    }
}
