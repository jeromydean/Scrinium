using Npgsql;

namespace Scrinium.Containers.Tests;

/// <summary>Runs one SQL query that returns one value, for checks against the catalog.</summary>
public static class PostgresScalar
{
  /// <summary>Returns the first column of the first row, or <c>null</c> when there is none.</summary>
  public static async Task<object?> QueryAsync(PostgresTestDatabase database, string sql, CancellationToken ct, params IReadOnlyList<NpgsqlParameter> parameters)
  {
    ArgumentNullException.ThrowIfNull(database);
    ArgumentException.ThrowIfNullOrWhiteSpace(sql);
    ArgumentNullException.ThrowIfNull(parameters);

    await using (NpgsqlConnection connection = await database.OpenConnectionAsync(ct))
    await using (NpgsqlCommand command = new(sql, connection))
    {
      foreach (NpgsqlParameter parameter in parameters)
      {
        command.Parameters.Add(parameter);
      }

      object? value = await command.ExecuteScalarAsync(ct);
      return value is DBNull ? null : value;
    }
  }
}