using Avalonia.Headless;
using Scrinium.Desktop.LiveCheck;

// Headless tests (PixelProbeTests) run on the same headless app the live check uses.
[assembly: AvaloniaTestApplication(typeof(LiveCheckApp))]