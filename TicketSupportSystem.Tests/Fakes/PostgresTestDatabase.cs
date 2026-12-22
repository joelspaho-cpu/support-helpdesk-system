using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using TicketSupportSystem.Data;

namespace TicketSupportSystem.Tests;

public sealed class PostgresTestDatabase : IAsyncLifetime
{
    private string _connectionString = string.Empty;

    // xUnit calls this once, before the first test
    public async Task InitializeAsync()
    {
        var config = new ConfigurationBuilder().AddUserSecrets<PostgresTestDatabase>()
                                               .AddEnvironmentVariables()
                                               .Build();

        var connectionString = config.GetConnectionString("TestConnection");
        if (string.IsNullOrWhiteSpace(connectionString)) throw new InvalidOperationException("ConnectionStrings:TestConnection is empty");

        var databaseName = new NpgsqlConnectionStringBuilder(connectionString).Database;
        if (string.IsNullOrWhiteSpace(databaseName)) throw new InvalidOperationException("The database name is empty");
        if (!databaseName.EndsWith("_test")) throw new InvalidOperationException("""The database name does not end with "_test" """);
        _connectionString = connectionString;
        
        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    // A new context each time, so every test starts with a clean change tracker
    public AppDbContext CreateContext() => new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(_connectionString)
            .Options);

    // xUnit calls this once, after the last test
    public Task DisposeAsync() => Task.CompletedTask;

    public async Task ResetAsync()
    {
        await using var db = CreateContext();

        var tableNames = db.Model.GetEntityTypes()
            .Select(entity => entity.GetTableName())
            .Where(name => name != null)
            .Distinct()
            .Select(name => $"\"{name}\"");

        // Safe to build as a string: the names come from our own EF model, never from user input
        var sql = $"TRUNCATE {string.Join(", ", tableNames)} RESTART IDENTITY CASCADE";
        var result = await db.Database.ExecuteSqlRawAsync(sql);
    }
}