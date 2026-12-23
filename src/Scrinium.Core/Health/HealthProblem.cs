namespace Scrinium.Core.Health;

/// <summary>Something wrong in the deployment, in plain words (ADMIN-1, <see cref="HealthProblemDetector"/>).</summary>
/// <param name="Code">A stable code, one of <see cref="HealthProblemCodes"/>.</param>
/// <param name="Severity">How bad it is.</param>
/// <param name="Title">One line: what is wrong.</param>
/// <param name="Explanation">What it means for users and what to do.</param>
/// <param name="Action">The fix the client offers.</param>
/// <param name="Since">The earliest time the evidence shows (UTC), or <c>null</c> when unknown.</param>
public sealed record HealthProblem(string Code, HealthProblemSeverity Severity, string Title, string Explanation, HealthProblemAction Action, DateTime? Since);