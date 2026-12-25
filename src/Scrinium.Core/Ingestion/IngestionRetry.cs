namespace Scrinium.Core.Ingestion;

/// <summary>When a failed ingestion stage is tried again.</summary>
public static class IngestionRetry
{
  /// <summary>Attempts at one stage before the job fails.</summary>
  public const int MaxAttempts = 5;

  /// <summary>The wait after the first failure; it doubles with each further failure.</summary>
  public static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(10);

  /// <summary>The longest wait between two attempts.</summary>
  public static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(5);

  /// <summary>How long a job waits for a file another job is still processing.</summary>
  public static readonly TimeSpan WaitForSourceFile = TimeSpan.FromSeconds(5);

  /// <summary>How long a job waits when the extractor or OCR server stays busy (ISSUE-18).</summary>
  public static readonly TimeSpan WaitForExtractor = TimeSpan.FromSeconds(30);

  /// <summary>The wait before the next attempt, after <paramref name="failedAttempts"/> failures in a row.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="failedAttempts"/> is below 1.</exception>
  public static TimeSpan DelayAfter(int failedAttempts)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(failedAttempts, 1);

    // Past 2^5 the delay is over the cap anyway; stop doubling before it can overflow.
    int doublings = Math.Min(failedAttempts - 1, 10);
    TimeSpan delay = FirstDelay * Math.Pow(2, doublings);
    return delay < MaxDelay ? delay : MaxDelay;
  }

  /// <summary><c>true</c> when a stage that failed <paramref name="failedAttempts"/> times must not be tried again.</summary>
  public static bool IsExhausted(int failedAttempts, int maxAttempts = MaxAttempts) => failedAttempts >= maxAttempts;
}