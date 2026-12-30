using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Dock.Settings;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Docking;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop;

/// <summary>The Avalonia application: opens the main window with its view model.</summary>
public sealed partial class App : Application
{
  private readonly IServiceProvider? _services;

  /// <summary>Creates the app without services (XAML previewer only).</summary>
  public App()
  {
  }

  /// <summary>Creates the app with the services from the composition root.</summary>
  public App(IServiceProvider services)
  {
    ArgumentNullException.ThrowIfNull(services);
    _services = services;
  }

  public override void Initialize()
  {
    ConfigureDock();
    Views.FilterLinkMenu.Register();
    AvaloniaXamlLoader.Load(this);
  }

  /// <summary>
  /// Dock's settings for the app (DOCK-1): a dragged tab's preview shows its title, never its content,
  /// because building the content there would take the page's live web view; Ctrl+Tab belongs to the
  /// app's own tab order, not Dock's document selector. Floating document windows close with the main
  /// window (UI-19). The drag guide marks its hot target and drop area (UI-19b) and is drawn in its own
  /// window, because a page's native web view covers anything drawn in the main window (UI-19a).
  /// </summary>
  public static void ConfigureDock()
  {
    DockSettings.ShowDockablePreviewOnDrag = false;
    DockSettings.SelectorEnabled = false;
    DockSettings.CloseFloatingWindowsOnMainWindowClose = true;
    DockSettings.UseFloatingDockAdorner = true;
    DockDropHighlight.Register();
  }

  public override void OnFrameworkInitializationCompleted()
  {
    if (_services is not null && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
    {
      MainWindowViewModel viewModel = _services.GetRequiredService<MainWindowViewModel>();
      desktop.MainWindow = new MainWindow { DataContext = viewModel };
      viewModel.CheckApiCommand.Execute(null);
    }

    base.OnFrameworkInitializationCompleted();
  }
}