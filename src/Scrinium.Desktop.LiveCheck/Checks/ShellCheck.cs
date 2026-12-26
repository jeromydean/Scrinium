using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-16: the shell. Search is the rail's active entry, Open is enabled only while a document is open
/// (UI-18), Processing (UI-20) and Home (UI-23a) are enabled, and the other areas are disabled ("coming soon"), so clicking one changes nothing; Ctrl+K moves the focus to the search box from the results
/// and from the viewer; the status bar names the API host. Saves the shell in the light and the dark
/// theme with results showing, to compare with design/ui-revamp/02-search-*.png.
/// </summary>
public sealed class ShellCheck : ILiveCheck
{
  private static readonly string[] ComingSoon = ["RailSaved", "RailTags", "RailInbox", "RailAudit"];

  public string Name => "shell";

  public string Description => "rail (Search active, Open only with a document open, Processing enabled, the rest coming soon), Ctrl+K from results and viewer, status bar; light and dark shell screenshots";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);

    Button search = session.Find<Button>("RailSearch");
    LiveSession.Expect(search.IsEffectivelyEnabled && search.Classes.Contains("active"), "Search is the rail's active entry.");
    Button open = session.Find<Button>("RailOpen");
    LiveSession.Expect(open.IsEffectivelyEnabled == session.ViewModel.Documents.HasDocuments, "Open is enabled only while a document is open.");
    LiveSession.Expect(session.Find<Button>("RailProcessing").IsEffectivelyEnabled, "Processing is enabled (UI-20).");
    LiveSession.Expect(session.Find<Button>("RailHome").IsEffectivelyEnabled, "Home is enabled (UI-23a).");
    foreach (string name in ComingSoon)
    {
      Button entry = session.Find<Button>(name);
      LiveSession.Expect(!entry.IsEffectivelyEnabled, $"{name} is disabled.");
      LiveSession.Expect(ToolTip.GetTip(entry) is string tip && tip.StartsWith("Coming soon: ", StringComparison.Ordinal), $"{name} has a 'Coming soon: …' tooltip naming its PLAN item.");
    }

    await session.SearchForUploadAsync(ct);
    ListBox results = session.Find<ListBox>("ResultsList");
    Dispatcher.UIThread.RunJobs();
    Control row = results.ContainerFromIndex(0) ?? throw new LiveCheckFailedException("The result row is not shown.");
    session.Click(row);
    LiveSession.Expect(row.IsFocused, "Clicking the result row focuses it.");

    session.Click(session.Find<Button>("RailSaved"));
    LiveSession.Expect(row.IsFocused && results.SelectedIndex == 0, "Clicking a disabled rail entry leaves the focus and the selection alone.");
    LiveSession.Expect(session.ViewModel.Documents.Documents.Count == 0 && session.ViewModel.Search.Results.Count == 1, "Clicking a disabled rail entry changes nothing.");

    PressCtrlK(session);
    TextBox searchBox = session.Find<TextBox>("SearchBox");
    LiveSession.Expect(searchBox.IsFocused, "Ctrl+K in the results focuses the search box.");

    string? connection = session.Find<TextBlock>("ConnectionText").Text;
    LiveSession.Expect(connection == "Connected to " + session.ViewModel.ApiHost, $"The status bar names the API host (it shows '{connection}').");

    session.Window.RequestedThemeVariant = ThemeVariant.Light;
    session.SaveScreenshot("shell-light");
    session.Window.RequestedThemeVariant = ThemeVariant.Dark;
    session.SaveScreenshot("shell-dark");
    session.Window.RequestedThemeVariant = null;

    await session.OpenUploadAsync(ct);
    await session.WaitForAsync(() => session.Find<DockPanel>("ViewerPanel").IsFocused, "the viewer to take the focus", ct);
    PressCtrlK(session);
    LiveSession.Expect(searchBox.IsFocused && session.ViewModel.Documents.Documents.Count == 1, "Ctrl+K in the document focuses the search box and leaves its tab open.");
  }

  private static void PressCtrlK(LiveSession session) =>
    session.PressKey(Key.K, PhysicalKey.K, RawInputModifiers.Control, "k");
}