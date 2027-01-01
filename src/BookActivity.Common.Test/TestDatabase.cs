using BookActivity.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BookActivity.Common.Test;

public static class TestDatabase
{
    private static readonly Lock Gate = new();
    private static readonly string Template = $"BookActivityTemplate_{Guid.NewGuid():N}";
    private static Task _migration;
    private static string _adminConnection;

    internal static async Task CloneAsync(NpgsqlConnectionStringBuilder target, IServiceProvider services)
    {
        var admin = new NpgsqlConnectionStringBuilder(target.ConnectionString) { Database = "postgres" };
        Task migration;
        lock (Gate)
        {
            migration = _migration ??= PrepareAsync(admin.ConnectionString, services);
        }

        await migration;
        await ExecuteAsync(admin.ConnectionString, $"CREATE DATABASE \"{target.Database}\" TEMPLATE \"{Template}\"");
    }

    private static async Task PrepareAsync(string admin, IServiceProvider services)
    {
        await ExecuteAsync(admin, $"CREATE DATABASE \"{Template}\"");
        _adminConnection = admin;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IDbContext>();
        // PostgreSQL cannot clone a template with idle connections.
        db.Database.SetConnectionString(new NpgsqlConnectionStringBuilder(admin)
        {
            Database = Template,
            Pooling = false
        }.ConnectionString);
        await db.Database.MigrateAsync();
    }

    public static async Task DropTemplateAsync()
    {
        if (_adminConnection != null)
            await ExecuteAsync(_adminConnection, $"DROP DATABASE \"{Template}\"");
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
