using Testcontainers.PostgreSql;

namespace Scrinium.Containers.Tests;

/// <summary>
/// The run's PostgreSQL container (<see cref="ContainerImages.Postgres"/>), started by the first test
/// that asks for a database and removed at the end of the run. Each test class gets its own database.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
  private readonly SemaphoreSlim _gate = new(1, 1);
  private readonly Dictionary<Type, PostgresTestDatabase> _databases = new();
  private PostgreSqlContainer? _container;

  /// <summary>Starts nothing: the container starts on first use, so skipped runs never contact a runtime.</summary>
  public ValueTask InitializeAsync() => ValueTask.CompletedTask;

  /// <summary>
  /// Returns <paramref name="testClass"/>'s database, creating it and applying the migrations on first
  /// call. Tests of one class share it and keep to their own rows.
  /// </summary>
  public async Task<PostgresTestDatabase> DatabaseForAsync(Type testClass, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(testClass);

    await _gate.WaitAsync(ct);
    try
    {
      if (_databases.TryGetValue(testClass, out PostgresTestDatabase? existing))
      {
        return existing;
      }

      string server = await StartAsync(ct);
      PostgresTestDatabase database = await PostgresTestDatabase.CreateMigratedAsync(server, TestNames.For(testClass), ct);
      _databases[testClass] = database;
      return database;
    }
    finally
    {
      _gate.Release();
    }
  }

  /// <summary>Creates a new empty database (no migrations) for one test; it goes with the container.</summary>
  public async Task<PostgresTestDatabase> CreateEmptyDatabaseAsync(Type testClass, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(testClass);

    await _gate.WaitAsync(ct);
    try
    {
      string server = await StartAsync(ct);
      return await PostgresTestDatabase.CreateEmptyAsync(server, TestNames.For(testClass), ct);
    }
    finally
    {
      _gate.Release();
    }
  }

  public async ValueTask DisposeAsync()
  {
    if (_container is not null)
    {
      // Ryuk is off with Podman, so removing the container is this fixture's job.
      await _container.DisposeAsync();
    }

    _gate.Dispose();
  }

  // Call with the gate held. Returns the server's connection string (database "postgres").
  private async Task<string> StartAsync(CancellationToken ct)
  {
    if (_container is null)
    {
      ContainerStart.EnsureEnabled();
      PostgreSqlContainer container = new PostgreSqlBuilder(ContainerImages.Postgres)
        .WithLabel(ContainerTestSettings.SessionLabel, ContainerTestSettings.SessionId)
        .Build();
      try
      {
        using (CancellationTokenSource timeout = ContainerStart.TimeoutSource(ct))
        {
          await container.StartAsync(timeout.Token);
        }
      }
      catch
      {
        // Not started: remove what was created, and let the next test try again.
        await container.DisposeAsync();
        throw;
      }

      _container = container;
    }

    return _container.GetConnectionString();
  }
}