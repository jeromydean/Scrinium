using Scrinium.Core.Health;

namespace Scrinium.API.Endpoints;

/// <summary>One problem in <c>GET /api/admin/health</c> (ADMIN-1).</summary>
/// <param name="Code">A stable code, e.g. <c>dead-letters</c>.</param>
/// <param name="Severity"><c>critical</c> or <c>warning</c>.</param>
/// <param name="Title">One line: what is wrong.</param>
/// <param name="Explanation">What it means for users and what to do.</param>
/// <param name="Action">The fix the client offers (see <see cref="HealthNames.Of(HealthProblemAction)"/>).</param>
/// <param name="Since">The earliest time the evidence shows (UTC), or <c>null</c>.</param>
public sealed record HealthProblemResponse(string Code, string Severity, string Title, string Explanation, string Action, DateTime? Since)
{
  /// <summary>Maps a problem.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="problem"/> is null.</exception>
  public static HealthProblemResponse From(HealthProblem problem)
  {
    ArgumentNullException.ThrowIfNull(problem);
    return new HealthProblemResponse(problem.Code, HealthNames.Of(problem.Severity), problem.Title, problem.Explanation, HealthNames.Of(problem.Action), problem.Since);
  }
}