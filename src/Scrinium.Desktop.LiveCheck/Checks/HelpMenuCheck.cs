using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Scrinium.Client.Help;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views.Help;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// HELP-1: the top bar's Help menu opens with its four entries; Keyboard shortcuts and About open as dialogs owned by
/// the main window, About lists the third-party notices shipped next to the app and shows their text, and Esc closes
/// both. The user guide only names its address (opening a browser is the user's check).
/// </summary>
public sealed class HelpMenuCheck : ILiveCheck
{
  public string Name => "help";

  public string Description => "the Help menu's shortcuts and About dialogs, About's shipped third-party notices; help-shortcuts and help-about screenshots";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    Button help = session.Find<Button>("HelpButton");
    LiveSession.Expect(help.IsEffectivelyEnabled, "The Help button is enabled.");
    session.Click(help);
    MenuFlyout menu = help.Flyout as MenuFlyout ?? throw new LiveCheckFailedException("The Help button has no menu.");
    await session.WaitForAsync(() => menu.IsOpen, "the Help menu to open", ct);
    List<string?> headers = menu.Items.OfType<MenuItem>().Select(i => i.Header as string).ToList();
    session.Note("Menu: " + string.Join(", ", headers));
    LiveSession.Expect(headers.SequenceEqual(["Keyboard shortcuts", "Search syntax", "User guide", "About Scrinium"]), "The menu lists Keyboard shortcuts, Search syntax, User guide and About Scrinium.");
    MenuItem guide = Item(menu, "HelpUserGuideItem");
    LiveSession.Expect(ToolTip.GetTip(guide) is Uri, "The User guide entry names its address.");
    session.Note("User guide: " + ToolTip.GetTip(guide));

    Window shortcuts = await OpenAsync(session, menu, "HelpShortcutsItem", ct);
    LiveSession.Expect(shortcuts is KeyboardShortcutsWindow, "Keyboard shortcuts opens its dialog.");
    session.Note("Saved " + session.SaveScreenshotOf(shortcuts, "help-shortcuts"));
    await CloseWithEscAsync(session, shortcuts, ct);

    session.Click(help);
    await session.WaitForAsync(() => menu.IsOpen, "the Help menu to open again", ct);
    Window about = await OpenAsync(session, menu, "HelpAboutItem", ct);
    LiveSession.Expect(about is AboutWindow, "About Scrinium opens its dialog.");
    HelpViewModel model = session.ViewModel.Help;
    await session.WaitForAsync(() => model.Notices.Count > 1 && model.NoticeText.Length > 0, "the shipped notices and the overview's text", ct);
    session.Note($"{model.Notices.Count} notices; {model.VersionText}");
    LiveSession.Expect(model.Notices[0].Name == FolderThirdPartyNotices.OverviewName, "The overview comes first.");
    LiveSession.Expect(!model.HasNoticeError, "Listing and reading the notices didn't fail.");
    ThirdPartyNotice? avalonia = model.Notices.FirstOrDefault(n => n.Name == "avalonia.txt");
    LiveSession.Expect(avalonia is not null, "avalonia.txt is among the notices.");
    model.SelectedNotice = avalonia;
    await model.NoticeTextLoading;
    await session.WaitForAsync(() => model.NoticeText.Contains("Avalonia", StringComparison.Ordinal), "Avalonia's license text", ct);
    session.Note("Saved " + session.SaveScreenshotOf(about, "help-about"));
    await CloseWithEscAsync(session, about, ct);
  }

  private static MenuItem Item(MenuFlyout menu, string name) =>
    menu.Items.OfType<MenuItem>().SingleOrDefault(i => i.Name == name) ?? throw new LiveCheckFailedException($"The Help menu has no {name}.");

  // The menu is a popup; its item raises Click as a click on it would, after the menu closes.
  private static async Task<Window> OpenAsync(LiveSession session, MenuFlyout menu, string name, CancellationToken ct)
  {
    MenuItem item = Item(menu, name);
    menu.Hide();
    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    Dispatcher.UIThread.RunJobs();
    await session.WaitForAsync(() => session.Window.OwnedWindows.Count == 1, $"{item.Header} to open its dialog", ct);
    return session.Window.OwnedWindows[0];
  }

  private static async Task CloseWithEscAsync(LiveSession session, Window dialog, CancellationToken ct)
  {
    LiveSession.PressKeyIn(dialog, Key.Escape, PhysicalKey.Escape);
    await session.WaitForAsync(() => session.Window.OwnedWindows.Count == 0, "Esc to close the dialog", ct);
  }
}