namespace Scrinium.Containers.Tests;

/// <summary>
/// Whether container tests run in this test run, and how their containers are labelled. Both come
/// from environment variables that <c>docker/container-tests.ps1</c> sets.
/// </summary>
public static class ContainerTestSettings
{
  /// <summary>Set to <c>1</c> to run the container tests; anything else skips them.</summary>
  public const string EnabledVariable = "SCRINIUM_CONTAINER_TESTS";

  /// <summary>The run's id, put on every container as <see cref="SessionLabel"/> so the script can remove leftovers.</summary>
  public const string SessionVariable = "SCRINIUM_CONTAINER_TESTS_SESSION";

  /// <summary>The label every container of this run carries.</summary>
  public const string SessionLabel = "scrinium.tests.session";

  /// <summary>Why a container test was skipped.</summary>
  public const string SkipReason = "Container test: set " + EnabledVariable + "=1, or run docker/container-tests.ps1.";

  /// <summary>
  /// True when <see cref="EnabledVariable"/> is <c>1</c>. Deliberately not "a container runtime was
  /// found": a broken runtime must fail the tests, never skip them.
  /// </summary>
  public static bool Enabled => Environment.GetEnvironmentVariable(EnabledVariable) == "1";

  /// <summary>The session id for <see cref="SessionLabel"/>: the script's, or a fixed one when run without it.</summary>
  public static string SessionId => Environment.GetEnvironmentVariable(SessionVariable) is { Length: > 0 } id ? id : "manual";
}