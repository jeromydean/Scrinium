using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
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

  public void Dispose()
  {
    Context.Dispose();
    _connection.Dispose();
  }
}