using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Material.Icons;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views.Account;
using Scrinium.Desktop.Views.Help;

namespace Scrinium.Desktop.Views.Shell;

/// <summary>
/// The top bar (UI-16). Its data context is the main window's view model. The code-behind moves the
/// focus to the search box (Ctrl+K), opens the syntax help on F1 in the search box (UI-15), and runs the
/// Help menu (HELP-1): its dialogs open as windows owned by the main window, and the user guide in the
/// browser. The account menu (UI-33) opens "My account" the same way. The theme switch (PREF-1) shows the moon in light and the sun in dark, and a click asks for the other.
/// </summary>
public sealed partial class TopBar : UserControl
{
  public TopBar()
  {
    InitializeComponent();
    SearchBox.AddHandler(KeyDownEvent, OnSearchBoxKeyDown, RoutingStrategies.Tunnel);
    ActualThemeVariantChanged += (_, _) => UpdateThemeToggle();
    UpdateThemeToggle();
  }

  /// <summary>The theme switch's tooltip in the light theme.</summary>
  public const string SwitchToDarkText = "Switch to dark theme";

  /// <summary>The theme switch's tooltip in the dark theme.</summary>
  public const string SwitchToLightText = "Switch to light theme";

  protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
  {
    base.OnAttachedToVisualTree(e);
    UpdateThemeToggle();
  }

  private bool IsShownDark => ActualThemeVariant == ThemeVariant.Dark;

  private void UpdateThemeToggle()
  {
    bool dark = IsShownDark;
    string text = dark ? SwitchToLightText : SwitchToDarkText;
    ThemeToggleIcon.Kind = dark ? MaterialIconKind.WeatherSunny : MaterialIconKind.WeatherNight;
    ToolTip.SetTip(ThemeToggleButton, text);
    AutomationProperties.SetName(ThemeToggleButton, text);
  }

  private void OnThemeToggleClick(object? sender, RoutedEventArgs e)
  {
    if (DataContext is MainWindowViewModel viewModel)
    {
      viewModel.ToggleThemeCommand.Execute(IsShownDark);
    }
  }

  /// <summary>Moves the keyboard focus to the search box and selects its text (Ctrl+K).</summary>
  /// <returns><c>true</c> when the box took the focus; <c>false</c> while it is disabled (signed out).</returns>
  public bool FocusSearchBox()
  {
    if (!SearchBox.Focus())
    {
      return false;
    }

    SearchBox.SelectAll();
    return true;
  }

  /// <summary>Opens the search syntax help under its button.</summary>
  public void ShowSearchHelp()
  {
    SearchHelpButton.Flyout?.ShowAt(SearchHelpButton);
  }

  /// <summary>Opens the keyboard shortcuts, owned by the main window; returns the window, or <c>null</c> when it can't open.</summary>
  public Window? ShowKeyboardShortcuts() => ShowHelpWindow(new KeyboardShortcutsWindow());

  /// <summary>Opens About Scrinium, owned by the main window; returns the window, or <c>null</c> when it can't open.</summary>
  public Window? ShowAbout() => ShowHelpWindow(new AboutWindow());

  /// <summary>Opens "My account" (UI-33), owned by the main window; returns the window, or <c>null</c> when nobody is signed in or it can't open.</summary>
  public Window? ShowAccount() =>
    DataContext is MainWindowViewModel { IsSignedIn: true } viewModel ? ShowDialog(new AccountWindow(), viewModel.Account) : null;

  private Window? ShowHelpWindow(Window dialog) =>
    DataContext is MainWindowViewModel viewModel ? ShowDialog(dialog, viewModel.Help) : null;

  private Window? ShowDialog(Window dialog, object dataContext)
  {
    if (TopLevel.GetTopLevel(this) is not Window owner)
    {
      return null;
    }

    dialog.DataContext = dataContext;
    dialog.RequestedThemeVariant = owner.ActualThemeVariant;

    // Not awaited: the dialog closes on its own (Esc or Close) and returns nothing.
    _ = dialog.ShowDialog(owner);
    return dialog;
  }

  private void OnShortcutsClick(object? sender, RoutedEventArgs e) => ShowKeyboardShortcuts();

  private void OnAboutClick(object? sender, RoutedEventArgs e) => ShowAbout();

  private void OnAccountClick(object? sender, RoutedEventArgs e) => ShowAccount();

  private void OnPreferencesClick(object? sender, RoutedEventArgs e) => (DataContext as MainWindowViewModel)?.ShowPreferencesCommand.Execute(null);

  private void OnSignOutClick(object? sender, RoutedEventArgs e) => (DataContext as MainWindowViewModel)?.SignOutCommand.Execute(null);

  private void OnSearchSyntaxClick(object? sender, RoutedEventArgs e) => ShowSearchHelp();

  private async void OnUserGuideClick(object? sender, RoutedEventArgs e)
  {
    // async void: an event handler. Launching only hands the address to the system's browser.
    if (DataContext is MainWindowViewModel { Help: { } help } && TopLevel.GetTopLevel(this) is { } topLevel)
    {
      await topLevel.Launcher.LaunchUriAsync(help.UserGuideUrl);
    }
  }

  /// <summary>Asked by ↓ in the search box to move the focus to the results (UI-31); returns <c>false</c> when none are shown.</summary>
  public Func<bool>? GoToResults { get; set; }

  private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
  {
    if (e.Key == Key.Down && e.KeyModifiers == KeyModifiers.None && GoToResults?.Invoke() == true)
    {
      e.Handled = true;
    }

    if (e.Key == Key.F1)
    {
      ShowSearchHelp();
      e.Handled = true;
    }
  }
}