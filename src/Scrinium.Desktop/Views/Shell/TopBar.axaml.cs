using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Material.Icons;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views.Help;

namespace Scrinium.Desktop.Views.Shell;

/// <summary>
/// The top bar (UI-16). Its data context is the main window's view model. The code-behind moves the
/// focus to the search box (Ctrl+K), opens the syntax help on F1 in the search box (UI-15), and runs the
/// Help menu (HELP-1): its dialogs open as windows owned by the main window, and the user guide in the
/// browser. The theme switch (PREF-1) shows the moon in light and the sun in dark, and a click asks for the other.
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

  private Window? ShowHelpWindow(Window dialog)
  {
    if (DataContext is not MainWindowViewModel { Help: { } help } || TopLevel.GetTopLevel(this) is not Window owner)
    {
      return null;
    }

    dialog.DataContext = help;
    dialog.RequestedThemeVariant = owner.ActualThemeVariant;

    // Not awaited: the dialog closes on its own (Esc or Close) and returns nothing.
    _ = dialog.ShowDialog(owner);
    return dialog;
  }

  private void OnShortcutsClick(object? sender, RoutedEventArgs e) => ShowKeyboardShortcuts();

  private void OnAboutClick(object? sender, RoutedEventArgs e) => ShowAbout();

  private void OnSearchSyntaxClick(object? sender, RoutedEventArgs e) => ShowSearchHelp();

  private async void OnUserGuideClick(object? sender, RoutedEventArgs e)
  {
    // async void: an event handler. Launching only hands the address to the system's browser.
    if (DataContext is MainWindowViewModel { Help: { } help } && TopLevel.GetTopLevel(this) is { } topLevel)
    {
      await topLevel.Launcher.LaunchUriAsync(help.UserGuideUrl);
    }
  }

  private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
  {
    if (e.Key == Key.F1)
    {
      ShowSearchHelp();
      e.Handled = true;
    }
  }
}