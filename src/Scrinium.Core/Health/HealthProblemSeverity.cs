namespace Scrinium.Core.Health;

/// <summary>How bad a problem is (ADMIN-1), worst first.</summary>
public enum HealthProblemSeverity
{
  /// <summary>Users are affected now, or soon will be.</summary>
  Critical = 0,

  /// <summary>Something to look at; users aren't blocked yet.</summary>
  Warning = 1,
}