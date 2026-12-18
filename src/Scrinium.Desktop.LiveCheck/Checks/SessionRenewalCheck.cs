using Avalonia.Controls;
using Scrinium.Client.Authentication;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-6: the client renews an access token that is about to expire with the refresh token, against
/// the real Keycloak, and keeps working with the new token. The run's sign-in reports a 30-second
/// lifetime (<see cref="TokenSignInFlow.ShortLifetime"/>), so the first API call has to renew.
/// </summary>
public sealed class SessionRenewalCheck : ILiveCheck
{
  public string Name => "renewal";

  public string Description => "an expiring access token is renewed at Keycloak with the refresh token, and search keeps working";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveTokens tokens = session.Tokens ?? throw new LiveCheckFailedException("The session has no token information.");
    LiveSession.Expect(tokens.HasRefreshToken, "A refresh token was given (run docker/ui-live-check.ps1, which sets SCRINIUM_LIVE_REFRESH_TOKEN).");

    await session.SearchForUploadAsync(ct);
    LiveSession.Expect(session.Find<ListBox>("ResultsList").ItemCount == session.Upload.SheetCount, $"The search with the renewed token finds the upload's {session.Upload.SheetCount} row(s).");

    TokenSession current = tokens.Store.Current
      ?? throw new LiveCheckFailedException("The client is no longer signed in: Keycloak refused the refresh token.");
    LiveSession.Expect(current.AccessToken != tokens.InitialAccessToken, "The access token was renewed (it differs from the one the run started with).");
    LiveSession.Expect(current.RefreshToken is not null, "The renewed session still has a refresh token.");
    TimeSpan left = (current.ExpiresAt ?? DateTimeOffset.MaxValue) - session.UtcNow;
    LiveSession.Expect(left > TimeSpan.FromMinutes(5), $"The renewed token lasts the realm's lifetime, not the run's 30 seconds (left: {left:hh\\:mm\\:ss}).");
    LiveSession.Expect(session.ViewModel.IsSignedIn && !session.ViewModel.HasSignInError, "The window still shows the user as signed in, with no error.");
    session.Note($"Access token renewed; it expires in {left:hh\\:mm\\:ss}.");
    session.SaveScreenshot("renewed-session");
  }
}