using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Scrinium.Client;
using Scrinium.Client.Authentication;
using Scrinium.Client.Uploads;
using Scrinium.Desktop.Authentication;
using Scrinium.Desktop.Storage;

namespace Scrinium.Desktop;

/// <summary>The desktop client's entry point and composition root.</summary>
internal static class Program
{
  [STAThread]
  public static int Main(string[] args)
  {
    // appsettings.json next to the app (optional), then the command line over it.
    IConfiguration configuration = new ConfigurationBuilder()
      .SetBasePath(AppContext.BaseDirectory)
      .AddJsonFile(ClientConfiguration.FileName, optional: true)
      .Build();
    ClientSettings settings = ClientArguments.Parse(args, ClientConfiguration.Read(configuration));

    ServiceCollection services = new();
    services.AddScriniumClient(settings);
    // AddScriniumClient registers the "oidc" HttpClient the flow uses.
    services.AddSingleton<ISignInFlow>(provider => new WebViewSignInFlow(
      provider.GetRequiredService<IHttpClientFactory>(),
      provider.GetRequiredService<IOptions<ScriniumClientOptions>>(),
      FindMainWindow));
    services.AddSingleton<IFilePicker>(_ => new AvaloniaFilePicker(FindMainWindow));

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

  private static Window? FindMainWindow() =>
    (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
}