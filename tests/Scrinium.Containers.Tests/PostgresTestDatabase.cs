using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Containers.Tests;

/// <summary>One test class's own database in the shared PostgreSQL container, with every migration applied.</summary>
public sealed class PostgresTestDatabase : IAsyncDisposable
{
  private readonly string _serverConnectionString;

  private PostgresTestDatabase(string serverConnectionString, string name)
  {
    _serverConnectionString = serverConnectionString;
    Name = name;
    NpgsqlConnectionStringBuilder builder = new(serverConnectionString) { Database = name };
    ConnectionString = builder.ConnectionString;
  }

  /// <summary>The database's name.</summary>
  public string Name { get; }

  /// <summary>A connection string for this database.</summary>
  public string ConnectionString { get; }

  /// <summary>Creates an empty database named <paramref name="name"/> (no migrations yet).</summary>
  public static async Task<PostgresTestDatabase> CreateEmptyAsync(string serverConnectionString, string name, CancellationToken ct)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(serverConnectionString);
    ArgumentException.ThrowIfNullOrWhiteSpace(name);

    PostgresTestDatabase database = new(serverConnectionString, name);
    await database.ExecuteOnServerAsync("CREATE DATABASE " + QuoteIdentifier(name), ct);
    return database;
  }

  /// <summary>Creates a database named <paramref name="name"/> and applies the real migrations.</summary>
  public static async Task<PostgresTestDatabase> CreateMigratedAsync(string serverConnectionString, string name, CancellationToken ct)
  {
    PostgresTestDatabase database = await CreateEmptyAsync(serverConnectionString, name, ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      await context.Database.MigrateAsync(ct);
    }

    return database;
  }

  /// <summary>A new context on this database; the caller disposes it.</summary>
  public ScriniumDbContext CreateContext()
  {
    DbContextOptions<ScriniumDbContext> options = new DbContextOptionsBuilder<ScriniumDbContext>()
      .UseNpgsql(ConnectionString)
      .Options;
    return new ScriniumDbContext(options);
  }

  /// <summary>Opens a plain connection on this database; the caller disposes it.</summary>
  public async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct)
  {
    NpgsqlConnection connection = new(ConnectionString);
    await connection.OpenAsync(ct);
    return connection;
  }

  /// <summary>Drops the database, closing whatever connections are still open on it.</summary>
  public async ValueTask DisposeAsync()
  {
    using (NpgsqlConnection pooled = new(ConnectionString))
    {
      NpgsqlConnection.ClearPool(pooled);
    }

    await ExecuteOnServerAsync("DROP DATABASE IF EXISTS " + QuoteIdentifier(Name) + " WITH (FORCE)", CancellationToken.None);
  }

  // Names come from TestNames, never from input; quoting keeps them a single identifier anyway.
  private static string QuoteIdentifier(string name) => new NpgsqlCommandBuilder().QuoteIdentifier(name);

  private async Task ExecuteOnServerAsync(string sql, CancellationToken ct)
  {
    await using (NpgsqlConnection connection = new(_serverConnectionString))
    {
      await connection.OpenAsync(ct);
      await using (NpgsqlCommand command = new(sql, connection))
      {
        await command.ExecuteNonQueryAsync(ct);
      }
    }
  }
}