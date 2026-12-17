using Avalonia;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Client;

namespace Scrinium.Desktop;

/// <summary>The desktop client's entry point and composition root.</summary>
internal static class Program
{
  [STAThread]
  public static int Main(string[] args)
  {
    Uri apiBaseUrl = ClientArguments.Parse(args);

    ServiceCollection services = new();
    services.AddScriniumClient(apiBaseUrl);

    using (ServiceProvider provider = services.BuildServiceProvider())
    {
      return BuildAvaloniaApp(() => new App(provider)).StartWithClassicDesktopLifetime(args);
    }
  }

  // Used by the XAML previewer, which creates the App without services.
  public static AppBuilder BuildAvaloniaApp() => BuildAvaloniaApp(() => new App());

  private static AppBuilder BuildAvaloniaApp(Func<App> createApp) =>
    AppBuilder.Configure(createApp)
      .UsePlatformDetect()
      .LogToTrace();
}