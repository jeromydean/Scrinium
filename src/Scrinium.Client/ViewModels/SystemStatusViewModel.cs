using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.Status;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The status bar's index status and session timer (UI-29). While someone is signed in it asks the API how far
/// the search index has caught up every <see cref="PollInterval"/> and recomputes the session timer from the
/// session's end (<see cref="IAuthenticationService.SessionEndsAt"/>). It shows nothing while signed out, and
/// hides the index status while the API can't answer.
/// </summary>
public sealed partial class SystemStatusViewModel : ObservableObject, IDisposable
{
  /// <summary>How often the index status is asked for and the session timer recomputed.</summary>
  public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);

  private readonly IScriniumApiClient _apiClient;
  private readonly IAuthenticationService _authentication;
  private readonly TimeProvider _timeProvider;
  private CancellationTokenSource? _polling;

  public SystemStatusViewModel(IScriniumApiClient apiClient, IAuthenticationService authentication, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(authentication);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _apiClient = apiClient;
    _authentication = authentication;
    _timeProvider = timeProvider;
  }

  /// <summary>What the index status says; <see cref="IndexStatusKind.Unknown"/> hides it.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsIndexStatusVisible), nameof(IsIndexing), nameof(HasIndexFailures))]
  public partial IndexStatusKind IndexKind { get; private set; }

  /// <summary>The index status text, e.g. "Indexing 12 changes"; <c>null</c> while hidden.</summary>
  [ObservableProperty]
  public partial string? IndexText { get; private set; }

  /// <summary><c>true</c> while the index status is shown.</summary>
  public bool IsIndexStatusVisible => IndexKind != IndexStatusKind.Unknown;

  /// <summary><c>true</c> while changes wait for the index.</summary>
  public bool IsIndexing => IndexKind == IndexStatusKind.Indexing;

  /// <summary><c>true</c> while some changes could not be indexed.</summary>
  public bool HasIndexFailures => IndexKind == IndexStatusKind.Failed;

  /// <summary>The session timer, e.g. "Session ends in 1 h 52 min if idle"; <c>null</c> while hidden.</summary>
  [ObservableProperty]
  [NotifyPropertyChangedFor(nameof(IsSessionTimerVisible))]
  public partial string? SessionText { get; private set; }

  /// <summary><c>true</c> while the session timer is shown.</summary>
  public bool IsSessionTimerVisible => SessionText is not null;

  /// <summary>Starts asking (at once, then every <see cref="PollInterval"/>) unless it already does. Call it on the UI thread.</summary>
  public void Start()
  {
    if (_polling is not null)
    {
      return;
    }

    _polling = new CancellationTokenSource();

    // Not awaited: it runs until Stop. Never faults.
    _ = PollAsync(_polling.Token);
  }

  /// <summary>Stops asking and hides both parts (sign-out, session end).</summary>
  public void Stop()
  {
    CancelPolling();
    IndexKind = IndexStatusKind.Unknown;
    IndexText = null;
    SessionText = null;
  }

  /// <summary>Asks for the index status once now, e.g. after an upload finished. Never throws for an API problem.</summary>
  public async Task RefreshIndexAsync(CancellationToken ct = default)
  {
    if (!_authentication.IsSignedIn)
    {
      return;
    }

    try
    {
      IndexStatus status = await _apiClient.GetIndexStatusAsync(ct);
      (IndexKind, IndexText) = status is null ? (IndexStatusKind.Unknown, null) : IndexStatusText.For(status);
    }
    catch (ScriniumApiException)
    {
      // Unreachable or an error: say nothing rather than something stale; the next poll asks again.
      IndexKind = IndexStatusKind.Unknown;
      IndexText = null;
    }
  }

  /// <summary>Recomputes the session timer from the session's end and the current time.</summary>
  public void RefreshSession() =>
    SessionText = _authentication.IsSignedIn ? SessionTimeText.For(_authentication.SessionEndsAt, _timeProvider.GetUtcNow()) : null;

  /// <summary>Stops asking.</summary>
  public void Dispose() => CancelPolling();

  private void CancelPolling()
  {
    if (_polling is null)
    {
      return;
    }

    _polling.Cancel();
    _polling.Dispose();
    _polling = null;
  }

  private async Task PollAsync(CancellationToken ct)
  {
    try
    {
      while (!ct.IsCancellationRequested)
      {
        RefreshSession();
        await RefreshIndexAsync(ct);
        await Task.Delay(PollInterval, _timeProvider, ct);
      }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
      // Stopped.
    }
  }
}