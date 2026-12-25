using System.Globalization;
using Avalonia.Data.Converters;

namespace Scrinium.Desktop.Docking;

/// <summary>Decides which tabs and tab strips show: documents have tabs, the search has none (UI-44).</summary>
public static class TabVisibility
{
  /// <summary>From a tab's dockable: <c>false</c> for the search.</summary>
  public static readonly IValueConverter Tab = new FuncValueConverter<object?, bool>(d => d is not SearchDocument);

  /// <summary>
  /// From a tab strip's items, bound together with their count so that it follows them: <c>false</c> while the search is
  /// the only one.
  /// </summary>
  public static readonly IMultiValueConverter Strip = new StripConverter();

  /// <summary>Returns whether a pane with these dockables shows its tab strip.</summary>
  /// <param name="dockables">The pane's dockables; <c>null</c> while it has none.</param>
  public static bool ShowsStrip(IEnumerable<object?>? dockables) => dockables?.Any(d => d is not SearchDocument) == true;

  private sealed class StripConverter : IMultiValueConverter
  {
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
      ShowsStrip(values.OfType<System.Collections.IEnumerable>().FirstOrDefault()?.Cast<object?>());
  }
}