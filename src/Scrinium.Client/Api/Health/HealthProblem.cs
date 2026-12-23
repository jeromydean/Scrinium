namespace Scrinium.Client.Api.Health;

/// <summary>One problem on the System status page (ADMIN-1).</summary>
/// <param name="Code">A stable code, e.g. <c>dead-letters</c>.</param>
/// <param name="Severity"><c>critical</c> or <c>warning</c>.</param>
/// <param name="Title">One line: what is wrong.</param>
/// <param name="Explanation">What it means and what to do.</param>
/// <param name="Action">The fix offered: <c>start-rebuild</c>, <c>retry-dead-letters</c>, <c>open-processing</c>, <c>open-search-index</c>, <c>open-services</c> or <c>none</c>.</param>
/// <param name="Since">The earliest time the evidence shows (UTC), or <c>null</c>.</param>
public sealed record HealthProblem(
  string Code,
  string Severity,
  string Title,
  string Explanation,
  string Action,
  DateTime? Since);