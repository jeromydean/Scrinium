namespace Scrinium.Client.Api;

/// <summary>One step in an upload's timeline (UI-20).</summary>
/// <param name="At">When it happened.</param>
/// <param name="Kind">"received", "stage_finished", "retry_scheduled", "failed", "restarted" or "lease_lost".</param>
/// <param name="Stage">The stage chip it belongs to, e.g. "Split"; <c>null</c> when none.</param>
/// <param name="Detail">A short detail, e.g. "38 pages"; <c>null</c> when none.</param>
public sealed record UploadEvent(DateTimeOffset At, string Kind, string? Stage, string? Detail)
{
  /// <summary><see cref="Kind"/> for the upload's receipt.</summary>
  public const string ReceivedKind = "received";

  /// <summary><see cref="Kind"/> for a finished stage.</summary>
  public const string StageFinishedKind = "stage_finished";

  /// <summary><see cref="Kind"/> for a failed attempt that is tried again.</summary>
  public const string RetryScheduledKind = "retry_scheduled";

  /// <summary><see cref="Kind"/> for the failure.</summary>
  public const string FailedKind = "failed";

  /// <summary><see cref="Kind"/> for a retry the user asked for.</summary>
  public const string RestartedKind = "restarted";

  /// <summary><see cref="Kind"/> for a job picked up again after its processing worker stopped answering (ADMIN-1).</summary>
  public const string LeaseLostKind = "lease_lost";
}