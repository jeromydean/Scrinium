namespace Scrinium.Desktop.LiveCheck;

/// <summary>
/// One behavior of the desktop client, checked against the running stack through the real window.
/// Fails by throwing <see cref="LiveCheckFailedException"/> (see <see cref="LiveSession.Expect"/>).
/// </summary>
public interface ILiveCheck
{
  /// <summary>The short name used with <c>--only</c>, e.g. <c>thumbnails</c>.</summary>
  string Name { get; }

  /// <summary>One sentence saying what is checked.</summary>
  string Description { get; }

  /// <summary>Runs the check. The viewer is closed and the results list is empty when it starts.</summary>
  /// <param name="session">The window, its view model and the uploaded document.</param>
  /// <param name="ct">Cancels the check.</param>
  /// <exception cref="LiveCheckFailedException">The behavior is not as expected.</exception>
  Task RunAsync(LiveSession session, CancellationToken ct);
}