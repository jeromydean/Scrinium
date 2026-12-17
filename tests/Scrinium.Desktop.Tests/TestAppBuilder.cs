using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Scrinium.Desktop.Tests.TestAppBuilder))]

namespace Scrinium.Desktop.Tests;

/// <summary>
/// Starts the real <see cref="App"/> (theme and styles, no services) on Avalonia's headless platform.
/// Skia drawing is on, so tests can capture rendered frames.
/// </summary>
public static class TestAppBuilder
{
  public static AppBuilder BuildAvaloniaApp() =>
    AppBuilder.Configure<App>()
      .UseSkia()
      .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}