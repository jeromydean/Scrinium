namespace Scrinium.Core.Models;

/// <summary>What a <see cref="Status"/> means (WORK-1): every status is in one of these four fixed categories.</summary>
public enum StatusCategory
{
  /// <summary>Nobody has started yet.</summary>
  New = 1,

  /// <summary>Someone is working on it.</summary>
  InProgress = 2,

  /// <summary>Finished. Closed.</summary>
  Done = 3,

  /// <summary>Stopped without being finished. Closed.</summary>
  Canceled = 4,
}