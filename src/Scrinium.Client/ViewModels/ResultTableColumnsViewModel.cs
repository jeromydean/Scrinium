using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Scrinium.Client.Preferences;

namespace Scrinium.Client.ViewModels;

/// <summary>
/// The results table's columns (UI-47): <see cref="Layout"/> follows the table's width, the columns in use and the widths the
/// person chose. A drag changes the layout at once and is saved with the machine's preferences when it ends.
/// </summary>
public sealed partial class ResultTableColumnsViewModel : ObservableObject
{
  private readonly LocalPreferencesService _preferences;
  private readonly SearchFiltersViewModel _filters;
  private ResultTableColumnWidths _chosen;
  private double _available;

  // The column being dragged, and the widest it can get. Set when the drag starts: a column that comes back while another
  // one shrinks must be able to go again before the button is released.
  private ResultTableColumn? _dragged;
  private double _dragMax;

  /// <summary>Creates the columns with the saved widths.</summary>
  /// <param name="preferences">Where the widths are kept.</param>
  /// <param name="filters">Says which of WORK-1's columns any document uses.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public ResultTableColumnsViewModel(LocalPreferencesService preferences, SearchFiltersViewModel filters)
  {
    ArgumentNullException.ThrowIfNull(preferences);
    ArgumentNullException.ThrowIfNull(filters);
    _preferences = preferences;
    _filters = filters;
    _chosen = preferences.Current.TableColumns;
    Layout = CreateLayout();
    preferences.Changed += OnPreferencesChanged;
    filters.PropertyChanged += OnFiltersChanged;
  }

  /// <summary>The columns' widths, for the header and every row.</summary>
  [ObservableProperty]
  public partial ResultTableLayout Layout { get; private set; }

  /// <summary>Tells how wide the columns are together; called when the table is resized.</summary>
  /// <param name="width">The width.</param>
  public void SetAvailableWidth(double width)
  {
    _available = width;
    Refresh();
  }

  /// <summary>Starts dragging a column's edge.</summary>
  /// <param name="column">A column that shows; not Title.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="column"/> has no width of its own.</exception>
  public void BeginResize(ResultTableColumn column)
  {
    _dragMax = Layout.MaxWidthOf(column);
    _dragged = column;
  }

  /// <summary>Gives the dragged column a width, within its limits and without hiding another column. Nothing without a drag.</summary>
  /// <param name="width">The width asked for.</param>
  public void ResizeTo(double width)
  {
    if (_dragged is not { } column)
    {
      return;
    }

    ResultTableColumnLimits limits = ResultTableColumnLimits.Of(column);
    int rounded = (int)Math.Floor(Math.Max(Math.Min(width, _dragMax), limits.Min));
    _chosen = _chosen.With(column, rounded == limits.Default ? null : rounded);
    Refresh();
  }

  /// <summary>Ends the drag and saves the width.</summary>
  public void EndResize()
  {
    _dragged = null;
    Save();
  }

  /// <summary>Gives a column its default width again and saves that.</summary>
  /// <param name="column">The column; not Title.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="column"/> has no width of its own.</exception>
  public void ResetWidth(ResultTableColumn column)
  {
    _dragged = null;
    _chosen = _chosen.With(column, null);
    Refresh();
    Save();
  }

  // The service saves nothing when the widths didn't change.
  private void Save()
  {
    ResultTableColumnWidths chosen = _chosen;
    _preferences.Update(p => p with { TableColumns = chosen });
  }

  // "Reset to defaults" on the Preferences screen.
  private void OnPreferencesChanged(object? sender, LocalPreferencesChangedEventArgs e)
  {
    if (e.Current.TableColumns != e.Previous.TableColumns)
    {
      _chosen = e.Current.TableColumns;
      Refresh();
    }
  }

  private void OnFiltersChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

  private void Refresh()
  {
    ResultTableLayout next = CreateLayout();
    if (!next.IsSameAs(Layout))
    {
      Layout = next;
    }
  }

  private ResultTableLayout CreateLayout()
  {
    List<ResultTableColumn> unused = [];
    foreach ((ResultTableColumn column, bool isUsed) in new[]
    {
      (ResultTableColumn.Status, _filters.IsStatusVisible),
      (ResultTableColumn.AssignedTo, _filters.IsAssignedToVisible),
      (ResultTableColumn.Due, _filters.IsDueVisible),
      (ResultTableColumn.DocumentDate, _filters.IsDocumentDateVisible),
    })
    {
      if (!isUsed)
      {
        unused.Add(column);
      }
    }

    return ResultTableLayout.For(_available, unused, _chosen);
  }
}