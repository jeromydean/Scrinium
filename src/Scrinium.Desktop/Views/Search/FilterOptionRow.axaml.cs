using Avalonia;

namespace Scrinium.Desktop.Views.Search;

/// <summary>A filter list's check box row (SEARCH-23), the same in every list. Its data context is a <see cref="Client.ViewModels.IFilterRow"/>.</summary>
public sealed partial class FilterOptionRow : FilterOptionControl
{
  /// <summary>What the list filters by, the end of the box's accessible name, e.g. "document type filter".</summary>
  public static readonly StyledProperty<string> FilterNameProperty =
    AvaloniaProperty.Register<FilterOptionRow, string>(nameof(FilterName), "filter");

  /// <summary>Whether the option is a group of people, which shows an icon.</summary>
  public static readonly StyledProperty<bool> IsGroupProperty =
    AvaloniaProperty.Register<FilterOptionRow, bool>(nameof(IsGroup));

  /// <summary>Creates the row.</summary>
  public FilterOptionRow()
  {
    InitializeComponent();
  }

  /// <summary>What the list filters by, the end of the box's accessible name, e.g. "document type filter".</summary>
  public string FilterName
  {
    get => GetValue(FilterNameProperty);
    set => SetValue(FilterNameProperty, value);
  }

  /// <summary>Whether the option is a group of people, which shows an icon.</summary>
  public bool IsGroup
  {
    get => GetValue(IsGroupProperty);
    set => SetValue(IsGroupProperty, value);
  }
}