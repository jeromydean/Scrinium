using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Containers.Tests;

// The real migrations on a real PostgreSQL: the parts SQLite's EnsureCreated never runs.
public sealed class MigrationTests
{
  private const string TriggerSql = """
    SELECT count(*) FROM pg_trigger t
    JOIN pg_class c ON c.oid = t.tgrelid
    WHERE t.tgname = @trigger AND c.relname = @table AND NOT t.tgisinternal
    """;

  private const string ViewSql = """
    SELECT count(*) FROM information_schema.views WHERE table_schema = 'public' AND table_name = @view
    """;

  private const string ColumnSql = """
    SELECT count(*) FROM information_schema.columns
    WHERE table_schema = 'public' AND table_name = @table AND column_name = @column AND data_type = 'uuid' AND is_nullable = 'YES'
    """;

  private readonly PostgresFixture _postgres;

  public MigrationTests(PostgresFixture postgres)
  {
    _postgres = postgres;
  }

  [ContainerFact]
  public async Task MigrateAsync_EmptyDatabase_AppliesEveryMigrationAndLeavesNonePending()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.CreateEmptyDatabaseAsync(GetType(), ct);
    await using (ScriniumDbContext context = database.CreateContext())
    {
      await context.Database.MigrateAsync(ct);

      Assert.Empty(await context.Database.GetPendingMigrationsAsync(ct));
      Assert.Equal(context.Database.GetMigrations(), await context.Database.GetAppliedMigrationsAsync(ct));
      Assert.NotEmpty(context.Database.GetMigrations());
    }
  }

  [ContainerFact]
  public async Task MigrateAsync_EmptyDatabase_CreatesTheNotifyTriggerOnOutboxDeliveries()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);

    object? count = await PostgresScalar.QueryAsync(
      database, TriggerSql, ct, new NpgsqlParameter("trigger", "OutboxDeliveries_Notify"), new NpgsqlParameter("table", "OutboxDeliveries"));

    Assert.Equal(1L, count);
  }

  [ContainerFact]
  public async Task MigrateAsync_EmptyDatabase_CreatesTheNotifyTriggerOnRenditionRequests()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);

    object? count = await PostgresScalar.QueryAsync(
      database, TriggerSql, ct, new NpgsqlParameter("trigger", "RenditionRequests_Notify"), new NpgsqlParameter("table", "RenditionRequests"));

    Assert.Equal(1L, count);
  }

  [ContainerFact]
  public async Task MigrateAsync_EmptyDatabase_CreatesTheDeadLetterView()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);

    object? count = await PostgresScalar.QueryAsync(database, ViewSql, ct, new NpgsqlParameter("view", "outbox_dead_letters"));

    Assert.Equal(1L, count);
  }

  [ContainerFact]
  public async Task MigrateAsync_EmptyDatabase_AddsTheNullableAnchorSheetColumnToBundles()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);

    object? count = await PostgresScalar.QueryAsync(database, ColumnSql, ct, new NpgsqlParameter("table", "Bundles"), new NpgsqlParameter("column", "AnchorSheetId"));

    Assert.Equal(1L, count);
  }

  [ContainerFact]
  public async Task NextAsync_TwoContexts_ReturnIncreasingDistinctNumbers()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    PostgresTestDatabase database = await _postgres.DatabaseForAsync(GetType(), ct);
    await using (ScriniumDbContext first = database.CreateContext())
    await using (ScriniumDbContext second = database.CreateContext())
    {
      PostgresDocumentNumberAllocator a = new(first);
      PostgresDocumentNumberAllocator b = new(second);

      long[] numbers =
      [
        await a.NextAsync(ct),
        await b.NextAsync(ct),
        await a.NextAsync(ct),
        await b.NextAsync(ct),
      ];

      Assert.Equal(numbers.Length, numbers.Distinct().Count());
      Assert.Equal(numbers.Order(), numbers);
    }
  }
}