using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Generators;
using Avalonia.Input;
using Avalonia.Layout;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// A virtualizing panel of fixed-size tiles in left-aligned rows (UI-30), for the results grid: only the rows on
/// screen plus one row before and after have containers, and containers are recycled. Avalonia 12.2 has only stack
/// and carousel virtualizing panels, and a plain wrap panel would make a container, and load a thumbnail, for every
/// loaded result. The arithmetic is in <see cref="TileLayout"/>. Containers are prepared and cleared through the
/// owner's <see cref="ItemContainerGenerator"/>, so the list's <c>ContainerPrepared</c> and <c>ContainerClearing</c>
/// fire as with any panel. A focused tile, and one being scrolled to, is kept while it is off screen.
/// </summary>
/// <remarks>
/// The container lifecycle (recycle keys, items that are their own containers) follows Avalonia's
/// <c>VirtualizingStackPanel</c> (MIT); no code was copied.
/// </remarks>
public sealed class VirtualizingTilePanel : VirtualizingPanel
{
  /// <summary>The width of one tile.</summary>
  public static readonly StyledProperty<double> ItemWidthProperty =
    AvaloniaProperty.Register<VirtualizingTilePanel, double>(nameof(ItemWidth), 176);

  /// <summary>The height of one tile.</summary>
  public static readonly StyledProperty<double> ItemHeightProperty =
    AvaloniaProperty.Register<VirtualizingTilePanel, double>(nameof(ItemHeight), 292);

  /// <summary>The gap between tiles, across and down.</summary>
  public static readonly StyledProperty<double> SpacingProperty =
    AvaloniaProperty.Register<VirtualizingTilePanel, double>(nameof(Spacing), 12);

  // The key a container was created with: containers of one key are interchangeable. Null: never pooled.
  private static readonly AttachedProperty<object?> RecycleKeyProperty =
    AvaloniaProperty.RegisterAttached<VirtualizingTilePanel, Control, object?>("RecycleKey");

  // The recycle key of an item that is its own container: it is hidden, never pooled.
  private static readonly object ItemIsItsOwnContainer = new();

  private readonly Dictionary<int, Control> _realized = new();
  private readonly Dictionary<object, Stack<Control>> _pool = new();
  private Rect _viewport;
  private bool _hasViewport;
  private (int Start, int End) _range;
  private int _scrollToIndex = -1;

  static VirtualizingTilePanel()
  {
    AffectsMeasure<VirtualizingTilePanel>(ItemWidthProperty, ItemHeightProperty, SpacingProperty);
  }

  /// <summary>Creates the panel.</summary>
  public VirtualizingTilePanel()
  {
    EffectiveViewportChanged += OnEffectiveViewportChanged;
  }

  /// <summary>The width of one tile.</summary>
  public double ItemWidth
  {
    get => GetValue(ItemWidthProperty);
    set => SetValue(ItemWidthProperty, value);
  }

  /// <summary>The height of one tile.</summary>
  public double ItemHeight
  {
    get => GetValue(ItemHeightProperty);
    set => SetValue(ItemHeightProperty, value);
  }

  /// <summary>The gap between tiles, across and down.</summary>
  public double Spacing
  {
    get => GetValue(SpacingProperty);
    set => SetValue(SpacingProperty, value);
  }

  /// <summary>The layout of the last measure.</summary>
  public TileLayout Layout { get; private set; } = new(0, 176, 292, 12);

  /// <summary>The indexes with a container now, in order.</summary>
  public IReadOnlyList<int> RealizedIndexes => [.. _realized.Keys.Order()];

  // Before the first viewport is known, this much is realized from the top.
  private const double FallbackViewportHeight = 800;

  /// <inheritdoc />
  protected override Size MeasureOverride(Size availableSize)
  {
    int count = Items.Count;
    double width = double.IsFinite(availableSize.Width) ? availableSize.Width : Math.Max(Bounds.Width, ItemWidth);
    Layout = new TileLayout(width, ItemWidth, ItemHeight, Spacing);
    if (ItemContainerGenerator is null)
    {
      return new Size(width, Layout.ExtentHeight(count));
    }

    _range = CurrentRange(count);

    // Recycle what left the range, unless it holds the focus or is being scrolled to.
    foreach (int index in _realized.Keys.ToList())
    {
      if (index >= _range.Start && index < _range.End)
      {
        continue;
      }

      Control element = _realized[index];
      if (index == _scrollToIndex || element.IsKeyboardFocusWithin)
      {
        continue;
      }

      _realized.Remove(index);
      Recycle(element);
    }

    if (_scrollToIndex >= _range.Start && _scrollToIndex < _range.End)
    {
      _scrollToIndex = -1;
    }

    Size tile = new(ItemWidth, ItemHeight);
    for (int index = _range.Start; index < _range.End; index++)
    {
      GetOrCreate(index).Measure(tile);
    }

    foreach ((int index, Control element) in _realized)
    {
      if (index < _range.Start || index >= _range.End)
      {
        element.Measure(tile);
      }
    }

    return new Size(width, Layout.ExtentHeight(count));
  }

  /// <inheritdoc />
  protected override Size ArrangeOverride(Size finalSize)
  {
    foreach ((int index, Control element) in _realized)
    {
      element.Arrange(Layout.Bounds(index));
    }

    return finalSize;
  }

  /// <inheritdoc />
  protected override Control? ScrollIntoView(int index)
  {
    if (index < 0 || index >= Items.Count || ItemContainerGenerator is null)
    {
      return null;
    }

    Control element = GetOrCreate(index);
    if (index < _range.Start || index >= _range.End)
    {
      // Kept until the viewport has moved to it, so the next measure doesn't recycle it first.
      _scrollToIndex = index;
      element.Measure(new Size(ItemWidth, ItemHeight));
      element.Arrange(Layout.Bounds(index));
      InvalidateMeasure();
    }

    element.BringIntoView();
    return element;
  }

  /// <inheritdoc />
  protected override Control? ContainerFromIndex(int index) =>
    _realized.TryGetValue(index, out Control? element) ? element : null;

  /// <inheritdoc />
  protected override int IndexFromContainer(Control container)
  {
    foreach ((int index, Control element) in _realized)
    {
      if (ReferenceEquals(element, container))
      {
        return index;
      }
    }

    return -1;
  }

  /// <inheritdoc />
  protected override IEnumerable<Control>? GetRealizedContainers() =>
    _realized.OrderBy(pair => pair.Key).Select(pair => pair.Value).ToList();

  /// <inheritdoc />
  protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
  {
    int count = Items.Count;
    int fromIndex = from is Control control ? IndexFromContainer(control) : -1;
    TileMove? move = direction switch
    {
      NavigationDirection.Left or NavigationDirection.Previous => TileMove.Left,
      NavigationDirection.Right or NavigationDirection.Next => TileMove.Right,
      NavigationDirection.Up => TileMove.Up,
      NavigationDirection.Down => TileMove.Down,
      NavigationDirection.First => TileMove.Home,
      NavigationDirection.Last => TileMove.End,
      NavigationDirection.PageUp => TileMove.PageUp,
      NavigationDirection.PageDown => TileMove.PageDown,
      _ => null,
    };
    if (move is null || count == 0)
    {
      return null;
    }

    int toIndex = Layout.Move(fromIndex, move.Value, count, Layout.RowsPerPage(_hasViewport ? _viewport.Height : FallbackViewportHeight));
    return toIndex == fromIndex && from is not null ? from : ScrollIntoView(toIndex);
  }

  /// <inheritdoc />
  protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
  {
    ArgumentNullException.ThrowIfNull(e);
    InvalidateMeasure();
    switch (e.Action)
    {
      case NotifyCollectionChangedAction.Add:
        Shift(e.NewStartingIndex, e.NewItems?.Count ?? 0);
        break;
      case NotifyCollectionChangedAction.Remove:
        int removed = e.OldItems?.Count ?? 0;
        RecycleRemoved(e.OldStartingIndex, removed);
        Shift(e.OldStartingIndex + removed, -removed);
        break;
      case NotifyCollectionChangedAction.Replace:
        RecycleRemoved(e.OldStartingIndex, e.OldItems?.Count ?? 0);
        break;
      default:
        RecycleRemoved(0, int.MaxValue);
        break;
    }

    _scrollToIndex = -1;
  }

  private (int Start, int End) CurrentRange(int count)
  {
    Rect viewport = _hasViewport ? _viewport : new Rect(0, 0, Layout.Width, FallbackViewportHeight);
    return Layout.RealizedRange(viewport.Top, viewport.Height, count);
  }

  private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
  {
    _viewport = e.EffectiveViewport;
    _hasViewport = true;
    if (CurrentRange(Items.Count) != _range)
    {
      InvalidateMeasure();
    }
  }

  private Control GetOrCreate(int index)
  {
    if (_realized.TryGetValue(index, out Control? realized))
    {
      return realized;
    }

    // ItemContainerGenerator is set: callers check it first.
    ItemContainerGenerator generator = ItemContainerGenerator!;
    object? item = Items[index];
    Control element;
    if (generator.NeedsContainer(item, index, out object? recycleKey))
    {
      if (recycleKey is not null && _pool.TryGetValue(recycleKey, out Stack<Control>? pooled) && pooled.Count > 0)
      {
        element = pooled.Pop();
        element.SetCurrentValue(IsVisibleProperty, true);
        generator.PrepareItemContainer(element, item, index);
        AddInternalChild(element);
        generator.ItemContainerPrepared(element, item, index);
      }
      else
      {
        element = generator.CreateContainer(item, index, recycleKey);
        element.SetValue(RecycleKeyProperty, recycleKey);
        generator.PrepareItemContainer(element, item, index);
        AddInternalChild(element);
        generator.ItemContainerPrepared(element, item, index);
      }
    }
    else
    {
      element = (Control)item!; // NeedsContainer is false only for an item that is a control.
      if (!element.IsSet(RecycleKeyProperty))
      {
        generator.PrepareItemContainer(element, element, index);
        AddInternalChild(element);
        element.SetValue(RecycleKeyProperty, ItemIsItsOwnContainer);
        generator.ItemContainerPrepared(element, item, index);
      }

      element.SetCurrentValue(IsVisibleProperty, true);
    }

    _realized[index] = element;
    return element;
  }

  private void Recycle(Control element)
  {
    object? recycleKey = element.GetValue(RecycleKeyProperty);
    if (recycleKey == ItemIsItsOwnContainer)
    {
      element.SetCurrentValue(IsVisibleProperty, false);
      return;
    }

    ItemContainerGenerator?.ClearItemContainer(element);
    if (recycleKey is not null)
    {
      if (!_pool.TryGetValue(recycleKey, out Stack<Control>? pooled))
      {
        pooled = new Stack<Control>();
        _pool[recycleKey] = pooled;
      }

      pooled.Push(element);
      element.SetCurrentValue(IsVisibleProperty, false);
    }

    RemoveInternalChild(element);
  }

  // The items at [start, start + count) left the collection.
  private void RecycleRemoved(int start, int count)
  {
    foreach (int index in _realized.Keys.Where(i => i >= start && i - start < count).ToList())
    {
      Control element = _realized[index];
      _realized.Remove(index);
      if (element.GetValue(RecycleKeyProperty) == ItemIsItsOwnContainer)
      {
        element.ClearValue(RecycleKeyProperty);
        RemoveInternalChild(element);
      }
      else
      {
        Recycle(element);
      }
    }
  }

  // Every container at or after start moves by delta.
  private void Shift(int start, int delta)
  {
    if (delta == 0)
    {
      return;
    }

    List<KeyValuePair<int, Control>> moved = _realized.Where(p => p.Key >= start).ToList();
    foreach (KeyValuePair<int, Control> pair in moved)
    {
      _realized.Remove(pair.Key);
    }

    foreach (KeyValuePair<int, Control> pair in moved)
    {
      _realized[pair.Key + delta] = pair.Value;
      ItemContainerGenerator?.ItemContainerIndexChanged(pair.Value, pair.Key, pair.Key + delta);
    }
  }
}