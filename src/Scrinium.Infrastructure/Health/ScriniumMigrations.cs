using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Health;

/// <summary>The database migrations this build knows (ADMIN-1), for the heartbeat's migration check.</summary>
public static class ScriniumMigrations
{
  /// <summary>The id of the latest migration in this build, e.g. <c>20261223043009_OutboxActors</c>.</summary>
  public static string LatestKnown { get; } = typeof(ScriniumDbContext).Assembly
    .GetTypes()
    .Select(t => t.GetCustomAttribute<MigrationAttribute>()?.Id)
    .OfType<string>()
    .Max(StringComparer.Ordinal) ?? string.Empty;
}