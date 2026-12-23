using Avalonia.Controls;
using Avalonia.Threading;
using Scrinium.Client.Status;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-29: the status bar shows the real index status from <c>GET /api/status/index</c> (up to date once the
/// check's upload has been indexed) and the session timer from the real Keycloak refresh token. Saves
/// status-bar.
/// </summary>
public sealed class StatusBarCheck : ILiveCheck
{
  private const int MaxAsks = 30;
  private static readonly TimeSpan AskInterval = TimeSpan.FromSeconds(1);

  public string Name => "status-bar";

  public string Description => "index status from the API reaches up to date after the upload is indexed; session timer from the refresh token; status-bar screenshot";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);

    // The check's upload is searchable, so its outbox rows have been delivered; ask once a second until the API agrees.
    for (int i = 0; i < MaxAsks && session.ViewModel.SystemStatus.IndexKind != IndexStatusKind.UpToDate; i++)
    {
      await session.ViewModel.SystemStatus.RefreshIndexAsync(ct);
      if (session.ViewModel.SystemStatus.IndexKind != IndexStatusKind.UpToDate)
      {
        await Task.Delay(AskInterval, ct);
      }
    }

    Dispatcher.UIThread.RunJobs();

    LiveSession.Expect(session.Find<Control>("IndexStatusPanel").IsVisible, "The index status is shown.");
    string? indexText = session.Find<TextBlock>("IndexStatusText").Text;
    LiveSession.Expect(indexText == IndexStatusText.UpToDate, $"The index status reads \"{IndexStatusText.UpToDate}\" (it reads \"{indexText}\").");
    LiveSession.Expect(session.Find<Control>("IndexStatusIcon").Classes.Contains("indexStatus"), "The index status icon has its up-to-date look.");
    session.Note("Index status: " + indexText);

    TextBlock timer = session.Find<TextBlock>("SessionTimerText");
    if (session.Tokens?.HasRefreshToken == true)
    {
      session.ViewModel.SystemStatus.RefreshSession();
      Dispatcher.UIThread.RunJobs();
      LiveSession.Expect(timer.IsVisible, "The session timer is shown.");
      LiveSession.Expect(timer.Text?.StartsWith("Session ends in ", StringComparison.Ordinal) == true && timer.Text.EndsWith(" if idle", StringComparison.Ordinal), $"The session timer reads \"Session ends in … if idle\" (it reads \"{timer.Text}\").");
      session.Note("Session timer: " + timer.Text);
    }
    else
    {
      session.Note("No refresh token was given, so the session timer is not checked.");
    }

    session.SaveScreenshot("status-bar");
  }
}