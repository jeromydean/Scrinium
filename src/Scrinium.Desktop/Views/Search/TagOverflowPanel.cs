using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Scrinium.Client.Metadata;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// A table row's tag chips on one line (UI-47): the ones that fit, then "+2" for the others, which its tooltip names. When not
/// even the first one fits, it is cut to the room there is.
/// </summary>
public sealed class TagOverflowPanel : Panel
{
  private const double Spacing = 4;

  // Beside the chips rather than one of Children, which belong to the ItemsControl.
  private readonly TextBlock _more = new() { Name = "MoreTags" };

  // How many chips are arranged.
  private int _shown;

  /// <summary>Creates the panel.</summary>
  public TagOverflowPanel()
  {
    ClipToBounds = true;
    _more.Classes.AddRange(["small", "muted"]);
    LogicalChildren.Add(_more);
    VisualChildren.Add(_more);
  }

  /// <summary>The text after the chips, "+2"; empty when all are shown.</summary>
  public string MoreText => _more.Text ?? string.Empty;

  /// <summary>
  /// Returns how many chips to show, at least one: all of them when they fit, else as many as fit with the "+n" after them.
  /// </summary>
  /// <param name="widths">The chips' widths, in order.</param>
  /// <param name="available">The room.</param>
  /// <param name="moreWidth">The room "+n" takes.</param>
  /// <exception cref="ArgumentNullException"><paramref name="widths"/> is null.</exception>
  public static int CountThatFits(IReadOnlyList<double> widths, double available, double moreWidth)
  {
    ArgumentNullException.ThrowIfNull(widths);
    if (widths.Sum() + (Spacing * (widths.Count - 1)) <= available)
    {
      return widths.Count;
    }

    int count = 0;
    double used = 0;
    while (count < widths.Count && used + widths[count] + Spacing + moreWidth <= available)
    {
      used += widths[count] + Spacing;
      count++;
    }

    return Math.Max(count, 1);
  }

  /// <inheritdoc />
  protected override Size MeasureOverride(Size availableSize)
  {
    Size unlimited = new(double.PositiveInfinity, availableSize.Height);
    foreach (Control chip in Children)
    {
      chip.Measure(unlimited);
    }

    if (Children.Count == 0)
    {
      ShowMore(0);
      _more.Measure(unlimited);
      return default;
    }

    // Measured with every chip but one left out, the widest text it can have.
    ShowMore(Children.Count - 1);
    _more.Measure(unlimited);
    _shown = CountThatFits(Children.Select(c => c.DesiredSize.Width).ToList(), availableSize.Width, _more.DesiredSize.Width);
    ShowMore(Children.Count - _shown);
    _more.Measure(unlimited);
    double moreRoom = _shown < Children.Count ? _more.DesiredSize.Width + Spacing : 0;
    if (_shown == 1 && Children[0].DesiredSize.Width + moreRoom > availableSize.Width)
    {
      Children[0].Measure(new Size(Math.Max(availableSize.Width - moreRoom, 0), availableSize.Height));
    }

    double width = Children.Take(_shown).Sum(c => c.DesiredSize.Width) + (Spacing * (_shown - 1)) + moreRoom;
    return new Size(Math.Min(width, availableSize.Width), Children.Max(c => c.DesiredSize.Height));
  }

  /// <inheritdoc />
  protected override Size ArrangeOverride(Size finalSize)
  {
    double x = 0;
    for (int i = 0; i < Children.Count; i++)
    {
      Control chip = Children[i];
      if (i < _shown)
      {
        chip.Arrange(new Rect(x, 0, chip.DesiredSize.Width, finalSize.Height));
        x += chip.DesiredSize.Width + Spacing;
      }
      else
      {
        // Out of sight, clipped by the panel. Hiding it would ask for a new measure from inside this one.
        chip.Arrange(new Rect(finalSize.Width + 10_000, 0, chip.DesiredSize.Width, finalSize.Height));
      }
    }

    double height = _more.DesiredSize.Height;
    _more.Arrange(new Rect(x, Math.Max((finalSize.Height - height) / 2, 0), _more.DesiredSize.Width, height));
    return finalSize;
  }

  private void ShowMore(int hidden)
  {
    string text = hidden == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"+{hidden}");
    if (_more.Text != text)
    {
      _more.Text = text;
    }

    string? names = hidden == 0 ? null : string.Join(", ", Children.Skip(Children.Count - hidden).Select(c => (c.DataContext as TagChipItem)?.Name));
    if (ToolTip.GetTip(_more) as string != names)
    {
      ToolTip.SetTip(_more, names);
    }
  }
}