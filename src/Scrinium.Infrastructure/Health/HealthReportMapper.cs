using System.Globalization;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scrinium.Core.Health;

namespace Scrinium.Infrastructure.Health;

/// <summary>
/// Turns a <see cref="HealthReport"/> into the checks a heartbeat stores (ADMIN-1). A healthy check slower than
/// <see cref="HealthOptions.SlowCheck"/> becomes degraded; a check stopped by its timeout reads "No answer within 5 s";
/// one that threw keeps its message. Numbers in a result's data are kept, anything else is dropped.
/// </summary>
public static class HealthReportMapper
{
  /// <summary>The checks of <paramref name="report"/>, in its order.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static IReadOnlyList<CheckedDependency> ToChecks(HealthReport report, HealthOptions options)
  {
    ArgumentNullException.ThrowIfNull(report);
    ArgumentNullException.ThrowIfNull(options);
    return report.Entries.Select(e => ToCheck(e.Key, e.Value, options)).ToList();
  }

  /// <summary>One entry as a stored check.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static CheckedDependency ToCheck(string name, HealthReportEntry entry, HealthOptions options)
  {
    ArgumentNullException.ThrowIfNull(name);
    ArgumentNullException.ThrowIfNull(options);
    CheckStatus status = entry.Status switch
    {
      HealthStatus.Healthy => CheckStatus.Healthy,
      HealthStatus.Degraded => CheckStatus.Degraded,
      _ => CheckStatus.Unhealthy,
    };
    string description = entry.Exception switch
    {
      OperationCanceledException => "No answer within " + FormatDuration(options.CheckTimeout) + ".",
      { } ex when string.IsNullOrWhiteSpace(entry.Description) => string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message,
      _ => entry.Description ?? string.Empty,
    };

    if (status == CheckStatus.Healthy && entry.Duration > options.SlowCheck)
    {
      status = CheckStatus.Degraded;
      description = "Slow: answered in " + FormatDuration(entry.Duration) + " (over " + FormatDuration(options.SlowCheck) + "). " + description;
    }

    return new CheckedDependency(name, status, entry.Duration, description, Numbers(entry.Data));
  }

  /// <summary>"1.4 s" or "350 ms": how long something took, for admins.</summary>
  public static string FormatDuration(TimeSpan duration) =>
    duration >= TimeSpan.FromSeconds(1)
      ? duration.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s"
      : ((long)duration.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + " ms";

  private static IReadOnlyDictionary<string, long> Numbers(IReadOnlyDictionary<string, object> data)
  {
    Dictionary<string, long> numbers = new();
    foreach ((string key, object value) in data)
    {
      if (value is long or int or short or byte)
      {
        numbers[key] = Convert.ToInt64(value, CultureInfo.InvariantCulture);
      }
    }

    return numbers.Count == 0 ? CheckedDependency.NoData : numbers;
  }
}