using Scrinium.Client.Api.Health;

namespace Scrinium.Client.Health;

/// <summary>One problem as the System status page shows it (ADMIN-1).</summary>
/// <param name="Problem">The problem.</param>
/// <param name="SinceText">"since 14:02", or <c>null</c>.</param>
public sealed record HealthProblemItem(HealthProblem Problem, string? SinceText)
{
  /// <summary><c>true</c> for a critical problem, <c>false</c> for a warning.</summary>
  public bool IsCritical => Problem.Severity == "critical";

  /// <summary>The fix's button text, or <c>null</c> when there is none.</summary>
  public string? ActionText => HealthText.Action(Problem.Action);

  /// <summary><c>true</c> when the problem has a fix to offer.</summary>
  public bool HasAction => ActionText is not null;

  /// <summary><c>true</c> when <see cref="SinceText"/> is set.</summary>
  public bool HasSince => SinceText is not null;
}