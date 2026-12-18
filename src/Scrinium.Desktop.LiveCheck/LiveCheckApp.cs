using Avalonia;
using Avalonia.Headless;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>The real <see cref="App"/> on Avalonia's headless platform, with Skia drawing for screenshots.</summary>
public static class LiveCheckApp
{
  /// <summary>Called by <see cref="HeadlessUnitTestSession.StartNew(Type)"/>.</summary>
  public static AppBuilder BuildAvaloniaApp() =>
    AppBuilder.Configure<App>()
      .UseSkia()
      .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}