using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views;

/// <summary>
/// A facts line whose values can be clicked to filter the search (UI-46): plain text and link buttons side by side. On one
/// line, the piece that reaches the end is cut with an ellipsis and the ones after it are left out; with
/// <see cref="Wraps"/> the pieces go on in the next line. The panel's own style classes go to its texts.
/// </summary>
public sealed class DetailPartsPanel : Panel
{
  /// <summary>The line's pieces; <c>null</c> or empty shows nothing.</summary>
  public static readonly StyledProperty<IReadOnlyList<DetailPart>?> PartsProperty =
    AvaloniaProperty.Register<DetailPartsPanel, IReadOnlyList<DetailPart>?>(nameof(Parts));

  /// <summary>Run with a piece's <see cref="FilterLink"/> when it is clicked.</summary>
  public static readonly StyledProperty<ICommand?> LinkCommandProperty =
    AvaloniaProperty.Register<DetailPartsPanel, ICommand?>(nameof(LinkCommand));

  /// <summary>Whether pieces that don't fit go on in the next line.</summary>
  public static readonly StyledProperty<bool> WrapsProperty =
    AvaloniaProperty.Register<DetailPartsPanel, bool>(nameof(Wraps));

  // Less room than this shows nothing but an ellipsis.
  private const double MinPieceWidth = 12;

  // A longer piece is cut, like the other values in Details; the file metadata window shows it whole.
  private const int MaxPieceLines = 3;

  static DetailPartsPanel()
  {
    PartsProperty.Changed.AddClassHandler<DetailPartsPanel>((panel, _) => panel.Rebuild());
    AffectsMeasure<DetailPartsPanel>(WrapsProperty);
  }

  /// <summary>The line's pieces; <c>null</c> or empty shows nothing.</summary>
  public IReadOnlyList<DetailPart>? Parts
  {
    get => GetValue(PartsProperty);
    set => SetValue(PartsProperty, value);
  }

  /// <summary>Run with a piece's <see cref="FilterLink"/> when it is clicked.</summary>
  public ICommand? LinkCommand
  {
    get => GetValue(LinkCommandProperty);
    set => SetValue(LinkCommandProperty, value);
  }

  /// <summary>Whether pieces that don't fit go on in the next line.</summary>
  public bool Wraps
  {
    get => GetValue(WrapsProperty);
    set => SetValue(WrapsProperty, value);
  }

  /// <summary>The whole line as text.</summary>
  public string Text => DetailPart.TextOf(Parts ?? []);

  /// <summary>The links shown, in order.</summary>
  public IEnumerable<Button> Links => Children.OfType<Button>();

  protected override Size MeasureOverride(Size availableSize)
  {
    double x = 0;
    double y = 0;
    double lineHeight = 0;
    double width = 0;
    foreach (Control child in Children)
    {
      child.Measure(new Size(Wraps ? availableSize.Width : Math.Max(availableSize.Width - x, 0), double.PositiveInfinity));
      if (Wraps && x > 0 && x + child.DesiredSize.Width > availableSize.Width)
      {
        y += lineHeight;
        x = 0;
        lineHeight = 0;
      }

      x += child.DesiredSize.Width;
      lineHeight = Math.Max(lineHeight, child.DesiredSize.Height);
      width = Math.Max(width, x);
    }

    return new Size(Math.Min(width, availableSize.Width), y + lineHeight);
  }

  protected override Size ArrangeOverride(Size finalSize)
  {
    double x = 0;
    double y = 0;
    double lineHeight = 0;
    foreach (Control child in Children)
    {
      Size size = child.DesiredSize;
      if (Wraps && x > 0 && x + size.Width > finalSize.Width + 0.5)
      {
        y += lineHeight;
        x = 0;
        lineHeight = 0;
      }

      double room = Math.Max(finalSize.Width - x, 0);
      bool fits = Wraps || size.Width <= room + 0.5 && room >= Math.Min(MinPieceWidth, size.Width);
      child.Arrange(fits ? new Rect(x, y, size.Width, size.Height) : new Rect(x, y, 0, 0));
      x += size.Width;
      lineHeight = Math.Max(lineHeight, size.Height);
    }

    return finalSize;
  }

  private void Rebuild()
  {
    Children.Clear();
    foreach (DetailPart part in Parts ?? [])
    {
      TextBlock text = new() { Text = part.Text, TextTrimming = TextTrimming.CharacterEllipsis };
      if (Wraps)
      {
        text.TextWrapping = TextWrapping.Wrap;
        text.MaxLines = MaxPieceLines;
      }

      text.Classes.AddRange(Classes.Where(c => !c.StartsWith(':')));
      if (part.Link is not FilterLink link)
      {
        Children.Add(text);
        continue;
      }

      Button button = new() { Content = text, CommandParameter = link };
      button.Classes.Add("valueLink");
      button.Bind(Button.CommandProperty, this.GetObservable(LinkCommandProperty));
      ToolTip.SetTip(button, link.ToolTip);
      AutomationProperties.SetName(button, link.ToolTip);
      Children.Add(button);
    }
  }
}