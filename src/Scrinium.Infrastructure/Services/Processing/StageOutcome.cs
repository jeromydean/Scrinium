namespace Scrinium.Infrastructure.Services.Processing;

/// <summary>How a stage that did not throw ended.</summary>
public enum StageOutcome
{
  /// <summary>The stage committed and moved the job to its next stage.</summary>
  Advanced,

  /// <summary>
  /// The job waits for something that isn't its fault, another job or a busy extractor, and was released until later,
  /// without counting an attempt.
  /// </summary>
  Deferred,

  /// <summary>Another worker took the job over (the lease ran out); nothing was committed.</summary>
  LeaseLost,
}