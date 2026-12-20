using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Scrinium.Client.Api;

namespace Scrinium.Desktop.Views;

/// <summary>
/// Shows a search hit's snippet: one run per part, with the parts that matched the query semi-bold
/// in dark text on a light yellow background, readable in the light and the dark theme. No markup is
/// parsed; the parts come from the API already split.
/// </summary>
public sealed class SnippetTextBlock : TextBlock
{
  /// <summary>The background of a matched part.</summary>
  public static readonly IBrush MatchBackground = new ImmutableSolidColorBrush(Color.Parse("#FFF3B0"));

  /// <summary>The text color of a matched part, dark on <see cref="MatchBackground"/> in both themes.</summary>
  public static readonly IBrush MatchForeground = new ImmutableSolidColorBrush(Color.Parse("#1F1A14"));

  /// <summary>The snippet's parts; <c>null</c> or empty shows nothing.</summary>
  public static readonly StyledProperty<IReadOnlyList<SnippetPart>?> PartsProperty =
    AvaloniaProperty.Register<SnippetTextBlock, IReadOnlyList<SnippetPart>?>(nameof(Parts));

  static SnippetTextBlock()
  {
    PartsProperty.Changed.AddClassHandler<SnippetTextBlock>((block, _) => block.Rebuild());
  }

  /// <summary>The snippet's parts; <c>null</c> or empty shows nothing.</summary>
  public IReadOnlyList<SnippetPart>? Parts
  {
    get => GetValue(PartsProperty);
    set => SetValue(PartsProperty, value);
  }

  // Styled like a TextBlock by the theme.
  protected override Type StyleKeyOverride => typeof(TextBlock);

  private void Rebuild()
  {
    InlineCollection inlines = new();
    foreach (SnippetPart part in Parts ?? [])
    {
      Run run = new(part.Text);
      if (part.Match)
      {
        run.FontWeight = FontWeight.SemiBold;
        run.Background = MatchBackground;
        run.Foreground = MatchForeground;
      }

      inlines.Add(run);
    }

    Inlines = inlines;
  }
}