using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// The style classes that say how narrow the results column is: "max800" while it is at most 800 px wide, and so on.
/// SearchView's styles hide the table's less important columns and the header's extras with them. They stand in for
/// container queries, whose cost for every control under them made scrolling the results stall.
/// </summary>
public static class ResultsWidthClasses
{
  // One per width that SearchView.axaml has a style for.
  private static readonly (int Width, string Name)[] Limits =
  [
    (1280, "max1280"),
    (1130, "max1130"),
    (1030, "max1030"),
    (900, "max900"),
    (805, "max805"),
    (800, "max800"),
    (690, "max690"),
    (665, "max665"),
    (650, "max650"),
    (480, "max480"),
  ];

  /// <summary>Returns the classes of a results column of this width, widest first.</summary>
  /// <param name="width">The column's width; 0 before it is laid out, which has none.</param>
  public static IReadOnlyList<string> For(double width) =>
    width > 0 ? [.. Limits.Where(l => width <= l.Width).Select(l => l.Name)] : [];

  /// <summary>Gives the results column the classes of its width and takes the others away.</summary>
  /// <param name="column">The results column.</param>
  /// <param name="width">Its width.</param>
  /// <exception cref="ArgumentNullException"><paramref name="column"/> is null.</exception>
  public static void Apply(Control column, double width)
  {
    ArgumentNullException.ThrowIfNull(column);
    IReadOnlyList<string> names = For(width);
    foreach ((_, string name) in Limits)
    {
      column.Classes.Set(name, names.Contains(name));
    }
  }
}