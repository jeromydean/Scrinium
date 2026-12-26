using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Scrinium.Client.Metadata;

namespace Scrinium.Desktop.Views;

/// <summary>A status's name on its category's colour (WORK-1), square where a tag is round. Without a name it takes no space.</summary>
public sealed class StatusChip : Decorator
{
  /// <summary>The status's name.</summary>
  public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<StatusChip, string?>(nameof(Text));

  /// <summary>The status's category, one of <see cref="Client.Api.StatusCategories"/>.</summary>
  public static readonly StyledProperty<string?> CategoryProperty = AvaloniaProperty.Register<StatusChip, string?>(nameof(Category));

  private readonly TagChipBorder _chip = new();
  private readonly TextBlock _text = new() { TextTrimming = TextTrimming.CharacterEllipsis };

  static StatusChip()
  {
    TextProperty.Changed.AddClassHandler<StatusChip>((chip, _) => chip.Refresh());
    CategoryProperty.Changed.AddClassHandler<StatusChip>((chip, _) => chip.Refresh());
  }

  /// <summary>Creates the label.</summary>
  public StatusChip()
  {
    _chip.Classes.Add("chip");
    _chip.Classes.Add("status");
    _chip.Child = _text;
    Child = _chip;
    Refresh();
  }

  /// <summary>The status's name.</summary>
  public string? Text
  {
    get => GetValue(TextProperty);
    set => SetValue(TextProperty, value);
  }

  /// <summary>The status's category, one of <see cref="Client.Api.StatusCategories"/>.</summary>
  public string? Category
  {
    get => GetValue(CategoryProperty);
    set => SetValue(CategoryProperty, value);
  }

  private void Refresh()
  {
    _text.Text = Text;
    _chip.Swatch = StatusColors.For(Category);
    _chip.IsVisible = !string.IsNullOrEmpty(Text);
    AutomationProperties.SetName(this, string.IsNullOrEmpty(Text) ? null : "Status " + Text);
  }
}