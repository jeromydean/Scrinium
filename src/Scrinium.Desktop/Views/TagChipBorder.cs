using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Styling;
using Scrinium.Client.Metadata;

namespace Scrinium.Desktop.Views;

/// <summary>
/// A <c>Border.chip</c> in a tag's colour (POC-5): the swatch's chip colour behind, its text colour for the
/// text inside, the light or dark pair following the theme. Every pair meets WCAG AA (<see cref="TagPalette"/>).
/// </summary>
public sealed class TagChipBorder : Border
{
  /// <summary>The tag's colours; <c>null</c> leaves the chip style's colours.</summary>
  public static readonly StyledProperty<TagSwatch?> SwatchProperty =
    AvaloniaProperty.Register<TagChipBorder, TagSwatch?>(nameof(Swatch));

  static TagChipBorder()
  {
    SwatchProperty.Changed.AddClassHandler<TagChipBorder>((chip, _) => chip.ApplyColors());
  }

  /// <summary>Creates the chip; it follows theme changes.</summary>
  public TagChipBorder()
  {
    ActualThemeVariantChanged += (_, _) => ApplyColors();
  }

  /// <summary>The tag's colours; <c>null</c> leaves the chip style's colours.</summary>
  public TagSwatch? Swatch
  {
    get => GetValue(SwatchProperty);
    set => SetValue(SwatchProperty, value);
  }

  // Styled like a Border, so Border.chip applies.
  protected override Type StyleKeyOverride => typeof(Border);

  private void ApplyColors()
  {
    if (Swatch is not TagSwatch swatch)
    {
      ClearValue(BackgroundProperty);
      ClearValue(BorderBrushProperty);
      ClearValue(TextElement.ForegroundProperty);
      return;
    }

    bool dark = ActualThemeVariant == ThemeVariant.Dark;
    Background = new SolidColorBrush(Color.Parse(dark ? swatch.DarkChip : swatch.LightChip));
    BorderBrush = Brushes.Transparent;
    SetValue(TextElement.ForegroundProperty, new SolidColorBrush(Color.Parse(dark ? swatch.DarkText : swatch.LightText)));
  }
}