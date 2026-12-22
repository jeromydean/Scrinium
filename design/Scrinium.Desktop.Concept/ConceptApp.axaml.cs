using Avalonia;
using Avalonia.Headless;
using Avalonia.Markup.Xaml;

namespace Scrinium.Desktop.Concept;

/// <summary>The concept's application: Fluent with a cooler, denser enterprise palette.</summary>
public sealed partial class ConceptApp : Application
{
  /// <summary>Called by <see cref="HeadlessUnitTestSession.StartNew(Type)"/>.</summary>
  public static AppBuilder BuildAvaloniaApp() =>
    AppBuilder.Configure<ConceptApp>()
      .UseSkia()
      .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

  /// <inheritdoc />
  public override void Initialize() => AvaloniaXamlLoader.Load(this);
}