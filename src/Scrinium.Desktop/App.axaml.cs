using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Client.ViewModels;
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
    AvaloniaXamlLoader.Load(this);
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