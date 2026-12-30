using Scrinium.Core.Interfaces;
using Scrinium.Core.Outbox;

namespace Scrinium.Infrastructure.Search;

/// <summary>
/// Keeps the search indexer from claiming work while the search index is unavailable (ISSUE-21). Each outage in a row
/// doubles the pause, from <see cref="FirstPause"/> to <see cref="MaxPause"/>; a successful update starts over. Held in
/// memory, one per Worker process.
/// </summary>
public sealed class SearchOutagePause : IOutboxConsumerGate
{
  /// <summary>The pause after the first outage.</summary>
  public static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(5);

  /// <summary>The longest pause.</summary>
  public static readonly TimeSpan MaxPause = TimeSpan.FromMinutes(1);

  private readonly TimeProvider _timeProvider;
  private readonly Lock _lock = new();
  private TimeSpan _nextPause = FirstPause;
  private DateTimeOffset _until = DateTimeOffset.MinValue;

  /// <summary>Creates the pause, not started.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> is null.</exception>
  public SearchOutagePause(TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(timeProvider);
    _timeProvider = timeProvider;
  }

  /// <inheritdoc />
  public string Consumer => OutboxSubscriptions.SearchIndexer;

  /// <inheritdoc />
  public Task<bool> IsOpenAsync(CancellationToken ct = default)
  {
    lock (_lock)
    {
      return Task.FromResult(_timeProvider.GetUtcNow() >= _until);
    }
  }

  /// <summary>An update found the index unavailable: starts the next pause.</summary>
  /// <returns>How long it lasts.</returns>
  public TimeSpan Start()
  {
    lock (_lock)
    {
      TimeSpan pause = _nextPause;
      _until = _timeProvider.GetUtcNow() + pause;
      _nextPause = pause * 2 < MaxPause ? pause * 2 : MaxPause;
      return pause;
    }
  }

  /// <summary>An update succeeded: ends any pause, and the next outage starts at <see cref="FirstPause"/> again.</summary>
  public void Reset()
  {
    lock (_lock)
    {
      _until = DateTimeOffset.MinValue;
      _nextPause = FirstPause;
    }
  }
}