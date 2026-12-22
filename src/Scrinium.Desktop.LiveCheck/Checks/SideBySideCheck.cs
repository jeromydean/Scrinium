using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Docking;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-19: two fresh 3-page PDFs. The first opens in the main pane; Escape brings the search back, and Ctrl+Enter on
/// the second's row opens it in a beside pane and the search turns narrow; a click on the first's tab shows both side
/// by side. Both Link pages toggles show; once both are on, a real Right key in one document flips both, and their page
/// boxes read 2. Saves the side-by-side view in the light and the dark theme, to compare with
/// design/ui-revamp/04-side-by-side-*.png.
/// </summary>
public sealed class SideBySideCheck : ILiveCheck
{
  public string Name => "side-by-side";

  public string Description => "Ctrl+Enter opens a result beside, the search turns narrow, Link pages flips both documents with real keys";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveUpload first = await LiveUpload.CreateAsync(session.ApiClient, NewRunId(), TimeProvider.System, ct);
    LiveUpload second = await LiveUpload.CreateAsync(session.ApiClient, NewRunId(), TimeProvider.System, ct);
    DocumentWorkspaceViewModel workspace = session.ViewModel.Documents;

    await session.OpenAsync(first, ct);
    DocumentViewModel left = session.ActiveDocument;

    session.PressKey(Key.Escape, PhysicalKey.Escape);
    await session.WaitForAsync(() => workspace.IsSearchActive, "the search tab after Escape in the document", ct);
    await session.SearchForAsync(second, ct);
    ListBox results = session.Find<ListBox>("ResultsList");
    Dispatcher.UIThread.RunJobs();
    Control row = results.ContainerFromIndex(0) ?? throw new LiveCheckFailedException("The result row is not shown.");
    session.Click(row);
    session.PressKey(Key.Enter, PhysicalKey.Enter, RawInputModifiers.Control, null);
    await session.WaitForAsync(
      () => workspace.HasBesidePane && workspace.Documents.Count == 2 && workspace.Documents[1] is { IsShown: true, IsLoading: false },
      "the second document in a beside pane",
      ct);
    DocumentViewModel right = workspace.Documents[1];
    LiveSession.Expect(right.BundleId == second.BundleId, "The beside pane shows the second upload.");
    await session.WaitForAsync(() => session.ViewModel.IsSearchNarrow, "the search beside it to turn narrow", ct);
    session.SaveScreenshot("side-by-side-search");

    session.Click(TabItemOf(session, left));
    await session.WaitForAsync(() => left.IsShown && right.IsShown && left.CanLinkPages && right.CanLinkPages, "both documents shown side by side", ct);

    List<ToggleButton> toggles = LinkToggles(session);
    LiveSession.Expect(toggles.Count == 2 && toggles.All(t => t.IsEffectivelyVisible), $"Each document shows a Link pages toggle (got {toggles.Count}).");
    foreach (ToggleButton toggle in toggles)
    {
      session.Click(toggle);
    }

    LiveSession.Expect(left.IsPageLinked && right.IsPageLinked, "Both toggles are on after a click each.");
    session.PressKey(Key.Right, PhysicalKey.ArrowRight);
    await session.WaitForAsync(
      () => left is { CurrentIndex: 1, IsLoading: false } && right is { CurrentIndex: 1, IsLoading: false },
      "both documents on page 2 after one Right key",
      ct);
    string[] boxes = [.. PageBoxes(session)];
    session.Note("Page boxes: " + string.Join(", ", boxes));
    LiveSession.Expect(boxes.SequenceEqual(["2", "2"]), $"Both page boxes read 2 (got {string.Join(", ", boxes)}).");

    await session.WaitForAsync(
      () => workspace.Documents.All(d => d.Thumbnails.Count == d.PageCount && d.Thumbnails.All(t => t.Image is not null || t.HasFailed)),
      "both strips' thumbnails",
      ct);
    session.Window.RequestedThemeVariant = ThemeVariant.Light;
    session.SaveScreenshot("side-by-side-light");
    session.Window.RequestedThemeVariant = ThemeVariant.Dark;
    session.SaveScreenshot("side-by-side-dark");
    session.Window.RequestedThemeVariant = null;
  }

  private static string NewRunId() => Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

  private static DocumentTabStripItem TabItemOf(LiveSession session, DocumentViewModel document)
  {
    Dispatcher.UIThread.RunJobs();
    return session.Window.GetVisualDescendants().OfType<DocumentTabStripItem>()
      .FirstOrDefault(t => t.DataContext is DocumentTab tab && ReferenceEquals(tab.Document, document))
      ?? throw new LiveCheckFailedException("The document has no tab.");
  }

  private static List<ToggleButton> LinkToggles(LiveSession session)
  {
    Dispatcher.UIThread.RunJobs();
    return [.. session.Window.GetVisualDescendants().OfType<ToggleButton>().Where(t => t.Name == "LinkPagesButton" && t.IsEffectivelyVisible)];
  }

  private static IEnumerable<string> PageBoxes(LiveSession session) =>
    session.Window.GetVisualDescendants().OfType<TextBox>()
      .Where(b => b.Name == "PageBox" && b.IsEffectivelyVisible)
      .Select(b => (b.Text ?? string.Empty).Trim());
}