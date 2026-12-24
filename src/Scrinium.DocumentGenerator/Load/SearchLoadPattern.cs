namespace Scrinium.DocumentGenerator.Load;

/// <summary>How the search load changes over time (ADMIN-4).</summary>
public enum SearchLoadPattern
{
  /// <summary>Always the same rate.</summary>
  Steady,

  /// <summary>Rises and falls between 0.2 and 1.8 times the rate every 5 minutes, so a chart shows it.</summary>
  Wave,
}