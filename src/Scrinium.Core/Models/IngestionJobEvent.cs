using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// One step in an upload's timeline (API-2): when it arrived, when each stage finished, retries, a failure
/// and a restart. Written by the job repository in the same transaction as the change it records. Shown to
/// everyone who may see the upload, so <see cref="Detail"/> never holds an exception message.
/// </summary>
public sealed class IngestionJobEvent
{
  /// <summary>The maximum stored length of <see cref="Detail"/>.</summary>
  public const int MaxDetailLength = 200;

  private IngestionJobEvent() { }

  /// <summary>The event's number, increasing in the order the events were written.</summary>
  public long Id { get; private set; }

  /// <summary>The job the event belongs to.</summary>
  public Identity JobId { get; private set; } = default!;

  /// <summary>When it happened (UTC).</summary>
  public DateTime At { get; private set; }

  /// <summary>What happened.</summary>
  public IngestionJobEventKind Kind { get; private set; }

  /// <summary>The stage it concerns; <c>null</c> for <see cref="IngestionJobEventKind.Received"/> and <see cref="IngestionJobEventKind.Restarted"/>.</summary>
  public IngestionStage? Stage { get; private set; }

  /// <summary>A short note for people, e.g. "38 pages"; <c>null</c> when there is nothing to add.</summary>
  public string? Detail { get; private set; }

  /// <summary>Creates an event. A longer <paramref name="detail"/> is cut to <see cref="MaxDetailLength"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="jobId"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="at"/> is not UTC.</exception>
  public static IngestionJobEvent Create(Identity jobId, DateTime at, IngestionJobEventKind kind, IngestionStage? stage, string? detail)
  {
    ArgumentNullException.ThrowIfNull(jobId);
    if (at.Kind != DateTimeKind.Utc)
    {
      throw new ArgumentException("The time must be UTC.", nameof(at));
    }

    string? trimmed = string.IsNullOrWhiteSpace(detail) ? null : detail.Trim();
    return new IngestionJobEvent
    {
      JobId = jobId,
      At = at,
      Kind = kind,
      Stage = stage,
      Detail = trimmed is { Length: > MaxDetailLength } ? trimmed[..MaxDetailLength] : trimmed,
    };
  }
}