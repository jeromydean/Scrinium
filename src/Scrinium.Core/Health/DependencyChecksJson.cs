using System.Text.Json;

namespace Scrinium.Core.Health;

/// <summary>Writes and reads the dependency checks a heartbeat stores (ADMIN-1).</summary>
public static class DependencyChecksJson
{
  private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

  /// <summary>The checks as a JSON array.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="checks"/> is null.</exception>
  public static string Write(IReadOnlyList<CheckedDependency> checks)
  {
    ArgumentNullException.ThrowIfNull(checks);
    List<StoredCheck> stored = checks
      .Select(c => new StoredCheck(c.Name, c.Status, (long)c.Duration.TotalMilliseconds, c.Description, c.Data))
      .ToList();
    return JsonSerializer.Serialize(stored, Options);
  }

  /// <summary>The checks of a JSON array written by <see cref="Write"/>; empty when it is blank or can't be read.</summary>
  public static IReadOnlyList<CheckedDependency> Read(string? json)
  {
    if (string.IsNullOrWhiteSpace(json))
    {
      return [];
    }

    try
    {
      List<StoredCheck>? stored = JsonSerializer.Deserialize<List<StoredCheck>>(json, Options);
      return stored is null
        ? []
        : stored
          .Where(s => !string.IsNullOrEmpty(s.Name))
          .Select(s => new CheckedDependency(s.Name, s.Status, TimeSpan.FromMilliseconds(s.DurationMs), s.Description ?? string.Empty, s.Data ?? CheckedDependency.NoData))
          .ToList();
    }
    catch (JsonException)
    {
      return [];
    }
  }

  private sealed record StoredCheck(string Name, CheckStatus Status, long DurationMs, string? Description, IReadOnlyDictionary<string, long>? Data);
}