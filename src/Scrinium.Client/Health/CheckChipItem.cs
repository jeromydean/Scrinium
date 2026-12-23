using System.Globalization;
using System.Text;
using Scrinium.Client.Api.Health;

namespace Scrinium.Client.Health;

/// <summary>One dependency check as a chip on a service's row (ADMIN-1); hovering shows <see cref="ToolTip"/>.</summary>
/// <param name="Check">The check.</param>
public sealed record CheckChipItem(DependencyCheck Check)
{
  /// <summary>The check's name.</summary>
  public string Name => Check.Name;

  /// <summary><c>true</c> when it passed.</summary>
  public bool IsHealthy => Check.Status == "healthy";

  /// <summary><c>true</c> when it passed slowly or partly.</summary>
  public bool IsDegraded => Check.Status == "degraded";

  /// <summary><c>true</c> when it failed.</summary>
  public bool IsUnhealthy => !IsHealthy && !IsDegraded;

  /// <summary>Its description, how long it took and its numbers, one per line.</summary>
  public string ToolTip
  {
    get
    {
      StringBuilder text = new();
      text.Append(Check.Description).AppendLine();
      text.Append(CultureInfo.InvariantCulture, $"Took {Check.DurationMs} ms");
      foreach (KeyValuePair<string, long> pair in (Check.Data ?? new Dictionary<string, long>()).OrderBy(p => p.Key, StringComparer.Ordinal))
      {
        text.AppendLine().Append(CultureInfo.InvariantCulture, $"{pair.Key}: {pair.Value}");
      }

      return text.ToString();
    }
  }
}