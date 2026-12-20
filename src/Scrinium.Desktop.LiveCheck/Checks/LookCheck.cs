using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Material.Icons.Avalonia;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-12: the header shows the signed-in user and a green connection dot, the real upload's row has
/// its file-type icon, the icon buttons draw their icons, and the window is captured in the light and
/// the dark theme with results, filters and the viewer for a person to look at.
/// </summary>
public sealed class LookCheck : ILiveCheck
{
  public string Name => "look";

  public string Description => "header, connection dot, icons and empty state; light and dark screenshots of results and viewer";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);

    Ellipse dot = session.Find<Ellipse>("ConnectionDot");
    LiveSession.Expect(dot.Classes.Contains("reachable"), "The connection dot is green against the running API.");
    LiveSession.Expect(!session.Find<Border>("InfoBar").IsVisible, "No info bar while the API is reachable.");
    LiveSession.Expect(session.Find<Border>("UserAvatar").IsVisible && session.ViewModel.UserInitials is { Length: > 0 }, "The header shows the user's avatar.");
    session.Note("Avatar initials: " + session.ViewModel.UserInitials);

    session.ViewModel.Search.Clear();
    Dispatcher.UIThread.RunJobs();
    LiveSession.Expect(session.Find<StackPanel>("StartState").IsVisible, "Before a search answers, the start state is shown.");
    session.SaveScreenshot("look-start");

    await session.SearchForUploadAsync(ct);
    await session.WaitForAsync(() => session.ViewModel.Search.Results[0].Image is not null || session.ViewModel.Search.Results[0].HasFailed, "the row's thumbnail", ct);
    Dispatcher.UIThread.RunJobs();
    Control row = session.Find<ListBox>("ResultsList").ContainerFromIndex(0)
      ?? throw new LiveCheckFailedException("The result row is not shown.");
    MaterialIcon fileIcon = row.GetVisualDescendants().OfType<MaterialIcon>().Single(i => i.Name == "ResultFileIcon");
    LiveSession.Expect(fileIcon.Kind == Material.Icons.MaterialIconKind.FilePdfBox, "The PDF upload's row shows the PDF icon.");
    LiveSession.Expect(fileIcon.GetVisualDescendants().Any(), "The file-type icon has its template (MaterialIconStyles is loaded).");

    session.Click(session.Find<ToggleButton>("FiltersButton"));
    session.SaveScreenshot("look-results-light");
    session.Window.RequestedThemeVariant = ThemeVariant.Dark;
    session.SaveScreenshot("look-results-dark");

    session.Click(session.Find<ToggleButton>("FiltersButton"));
    await session.OpenUploadAsync(ct);
    await session.WaitForAsync(() => session.ViewModel.Viewer.Thumbnails.All(t => t.Image is not null || t.HasFailed), "the viewer's thumbnails", ct);
    session.SaveScreenshot("look-viewer-dark");
    session.Window.RequestedThemeVariant = ThemeVariant.Light;
    session.SaveScreenshot("look-viewer-light");
    session.Window.RequestedThemeVariant = null;
  }
}