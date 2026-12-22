using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Scrinium.Desktop.Concept.Views;

namespace Scrinium.Desktop.Concept;

/// <summary>Renders every concept screen headless, in light and dark, to PNG files.</summary>
internal static class Program
{
  private sealed record Screen(string Name, Func<Window> Create, bool Dark);

  private static readonly Screen[] Screens =
  [
    new("01-home", () => new HomeWindow(), true),
    new("02-search", () => new SearchWindow(), true),
    new("03-document-tabs", () => new WorkspaceWindow(), true),
    new("04-side-by-side", () => new SplitWindow(), false),
    new("05-docking-drag", () => new SplitWindow { Dragging = true }, false),
    new("06-processing", () => new ProcessingWindow(), false),
    new("07-settings-users-groups", () => new UsersWindow(), false),
    new("08-settings-tags", () => new TagsWindow(), false),
  ];

  public static int Main(string[] args)
  {
    string output = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine("design", "ui-revamp"));
    Directory.CreateDirectory(output);
    HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(ConceptApp));
    session.Dispatch(() => Render(output), CancellationToken.None).GetAwaiter().GetResult();
    return 0;
  }

  private static void Render(string output)
  {
    foreach (Screen screen in Screens)
    {
      Save(screen.Create(), ThemeVariant.Light, Path.Combine(output, screen.Name + "-light.png"));
      if (screen.Dark)
      {
        Save(screen.Create(), ThemeVariant.Dark, Path.Combine(output, screen.Name + "-dark.png"));
      }
    }
  }

  private static void Save(Window window, ThemeVariant theme, string path)
  {
    window.RequestedThemeVariant = theme;
    window.Show();
    Dispatcher.UIThread.RunJobs();
    using (WriteableBitmap frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered."))
    {
      frame.Save(path, PngBitmapEncoderOptions.Default);
    }

    window.Close();
    Console.WriteLine(path);
  }
}