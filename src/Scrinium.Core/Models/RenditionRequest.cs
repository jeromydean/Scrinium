using Scrinium.Core.Ingestion;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// A request to render one missing rendition of a page (RENDER-1): the API adds it when a rendition is
/// asked for but not stored, and the processing worker renders it and deletes the row. One row per
/// page and kind, however often it is asked for. After the last attempt the row stays with
/// <see cref="FailedAt"/>, so the rendition is reported as not available instead of asked for again.
/// </summary>
public sealed class RenditionRequest
{
  /// <summary>The longest stored lease owner (a worker id).</summary>
  public const int MaxLeaseOwnerLength = OutboxDelivery.MaxLockedByLength;

  /// <summary>The longest stored error.</summary>
  public const int MaxErrorLength = OutboxDelivery.MaxErrorLength;

  private RenditionRequest() { }

  /// <summary>The source file the page belongs to.</summary>
  public Identity SourceFileId { get; private set; } = default!;

  /// <summary>The 0-based page or frame.</summary>
  public int SourceIndex { get; private set; }

  /// <summary>The rendition to render.</summary>
  public RenditionKind Kind { get; private set; }

  /// <summary>When it was first asked for (UTC).</summary>
  public DateTime RequestedAt { get; private set; }

  /// <summary>The worker rendering it, while its lease lasts.</summary>
  public string? LeaseOwner { get; private set; }

  /// <summary>When the lease ends (UTC); after that another worker may claim it.</summary>
  public DateTime? LeaseUntil { get; private set; }

  /// <summary>Failed attempts so far.</summary>
  public int Attempts { get; private set; }

  /// <summary>Not to be claimed before this time (UTC): the retry backoff.</summary>
  public DateTime NotBefore { get; private set; }

  /// <summary>When it failed for good (UTC), or <c>null</c> while it may still be rendered.</summary>
  public DateTime? FailedAt { get; private set; }

  /// <summary>The last error, or <c>null</c>.</summary>
  public string? LastError { get; private set; }

  /// <summary>Creates a new request, due at once.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="sourceFileId"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sourceIndex"/> is negative.</exception>
  public static RenditionRequest Create(Identity sourceFileId, int sourceIndex, RenditionKind kind, DateTimeOffset now)
  {
    ArgumentNullException.ThrowIfNull(sourceFileId);
    ArgumentOutOfRangeException.ThrowIfNegative(sourceIndex);

    DateTime utc = now.UtcDateTime;
    return new RenditionRequest
    {
      SourceFileId = sourceFileId,
      SourceIndex = sourceIndex,
      Kind = kind,
      RequestedAt = utc,
      NotBefore = utc,
    };
  }

  /// <summary>Cuts an error message to <see cref="MaxErrorLength"/>.</summary>
  public static string TruncateError(string error)
  {
    ArgumentNullException.ThrowIfNull(error);
    return error.Length <= MaxErrorLength ? error : error[..MaxErrorLength];
  }
}