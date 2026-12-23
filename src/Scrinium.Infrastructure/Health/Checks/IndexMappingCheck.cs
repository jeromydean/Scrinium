using Microsoft.Extensions.Diagnostics.HealthChecks;
using Scrinium.Infrastructure.Search;

namespace Scrinium.Infrastructure.Health.Checks;

/// <summary>
/// Reports what the Worker last found when it checked the live search index's mapping (ADMIN-1): out of date is
/// unhealthy (new changes wait until an admin rebuilds), not checked yet is degraded.
/// </summary>
public sealed class IndexMappingCheck : IHealthCheck
{
  /// <summary>The description while the mapping is up to date.</summary>
  public const string UpToDateDescription = "The search index has every field.";

  /// <summary>The description before the first check.</summary>
  public const string UnknownDescription = "Not checked yet: the Worker checks the mapping when OpenSearch answers.";

  private readonly SearchMappingState _state;

  /// <summary>Creates the check.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="state"/> is null.</exception>
  public IndexMappingCheck(SearchMappingState state)
  {
    ArgumentNullException.ThrowIfNull(state);
    _state = state;
  }

  /// <inheritdoc />
  public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
    Task.FromResult(_state.Status switch
    {
      SearchMappingStatus.UpToDate => HealthCheckResult.Healthy(UpToDateDescription),
      SearchMappingStatus.OutOfDate => HealthCheckResult.Unhealthy(_state.Problem),
      _ => HealthCheckResult.Degraded(UnknownDescription),
    });
}