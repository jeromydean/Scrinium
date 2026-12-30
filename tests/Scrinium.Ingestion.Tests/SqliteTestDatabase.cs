using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Ingestion.Tests;

/// <summary>An in-memory SQLite database that lives as long as this object.</summary>
public sealed class SqliteTestDatabase : IDisposable
{
  private readonly SqliteConnection _connection;

  public SqliteTestDatabase()
  {
    _connection = new SqliteConnection("Filename=:memory:");
    _connection.Open();

    DbContextOptions<ScriniumDbContext> options = new DbContextOptionsBuilder<ScriniumDbContext>()
      .UseSqlite(_connection)
      .Options;

    Context = new ScriniumDbContext(options);
    Context.Database.EnsureCreated();
  }

  public ScriniumDbContext Context { get; }

  /// <summary>Creates a second context on the same database whose commands pass through an interceptor. The caller disposes it.</summary>
  public ScriniumDbContext CreateContext(IInterceptor interceptor) =>
    new(new DbContextOptionsBuilder<ScriniumDbContext>()
      .UseSqlite(_connection)
      .AddInterceptors(interceptor)
      .Options);

  public void Dispose()
  {
    Context.Dispose();
    _connection.Dispose();
  }
}