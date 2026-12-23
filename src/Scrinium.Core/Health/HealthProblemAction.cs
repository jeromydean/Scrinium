namespace Scrinium.Core.Health;

/// <summary>The fix the client offers for a problem (ADMIN-1).</summary>
public enum HealthProblemAction
{
  /// <summary>No button.</summary>
  None = 0,

  /// <summary>Start a search index rebuild.</summary>
  StartRebuild = 1,

  /// <summary>Retry the dead outbox deliveries.</summary>
  RetryDeadLetters = 2,

  /// <summary>Open Processing filtered to the failed or stuck uploads.</summary>
  OpenProcessing = 3,

  /// <summary>Open the Search index page.</summary>
  OpenSearchIndex = 4,

  /// <summary>Scroll to the services list.</summary>
  OpenServices = 5,
}