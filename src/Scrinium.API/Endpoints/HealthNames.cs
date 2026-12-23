using Scrinium.Core.Health;
using Scrinium.Core.Search;

namespace Scrinium.API.Endpoints;

/// <summary>The JSON names of the health enums (ADMIN-1): lower case, like the other responses.</summary>
public static class HealthNames
{
  /// <summary><c>healthy</c>, <c>degraded</c> or <c>unhealthy</c>.</summary>
  public static string Of(CheckStatus status) => status switch
  {
    CheckStatus.Healthy => "healthy",
    CheckStatus.Degraded => "degraded",
    _ => "unhealthy",
  };

  /// <summary><c>api</c>, <c>worker</c> or <c>processing</c>.</summary>
  public static string Of(ServiceKind service) => service switch
  {
    ServiceKind.Api => "api",
    ServiceKind.Worker => "worker",
    _ => "processing",
  };

  /// <summary><c>live</c>, <c>silent</c> or <c>stopped</c>.</summary>
  public static string Of(InstanceState state) => state switch
  {
    InstanceState.Live => "live",
    InstanceState.Silent => "silent",
    _ => "stopped",
  };

  /// <summary><c>requested</c>, <c>building</c>, <c>finishing</c>, <c>done</c>, <c>failed</c> or <c>cancelled</c>.</summary>
  public static string Of(SearchIndexRebuildState state) => state switch
  {
    SearchIndexRebuildState.Requested => "requested",
    SearchIndexRebuildState.Building => "building",
    SearchIndexRebuildState.Finishing => "finishing",
    SearchIndexRebuildState.Done => "done",
    SearchIndexRebuildState.Failed => "failed",
    _ => "cancelled",
  };

  /// <summary><c>green</c>, <c>yellow</c> or <c>red</c>.</summary>
  public static string Of(IndexHealth health) => health switch
  {
    IndexHealth.Green => "green",
    IndexHealth.Yellow => "yellow",
    _ => "red",
  };

  /// <summary>
  /// The live mapping as the newest running Worker reported it: <c>up-to-date</c>, <c>out-of-date</c>, or <c>unknown</c>
  /// (no Worker reported, or it hasn't checked yet).
  /// </summary>
  public static string OfMapping(CheckedDependency? check) => check?.Status switch
  {
    CheckStatus.Healthy => "up-to-date",
    CheckStatus.Unhealthy => "out-of-date",
    _ => "unknown",
  };
}