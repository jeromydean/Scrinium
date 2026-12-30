using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// One button of the quick filter row (UI-46). Its data context is a <see cref="QuickFilterViewModel"/>. The code-behind opens
/// its list in a popup, which the preview's web view can't cover, and creates the list only while it is open. Choosing
/// leaves it open; Escape closes it and gives the focus back to the button, a click elsewhere closes it and keeps the
/// focus there.
/// </summary>
public sealed partial class QuickFilterButton : UserControl
{
  /// <summary>The list's width: room for names with their counts.</summary>
  public const double ListWidth = 304;

  private QuickFilterViewModel? _filter;
  private OutsidePressWatcher? _outsidePress;

  // The focused control in the list, to give the focus back when new counts move its row.
  private Control? _focused;

  public QuickFilterButton()
  {
    InitializeComponent();
    ListCard.Width = ListWidth;
    ClearButton.Click += OnClearClick;
    AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble);
    ListCard.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble);
    ListCard.AddHandler(GotFocusEvent, OnListGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
    ListCard.AddHandler(LostFocusEvent, OnListLostFocus, RoutingStrategies.Bubble, handledEventsToo: true);
  }

  private MainWindowViewModel? Main => this.FindLogicalAncestorOfType<QuickFilterRow>()?.DataContext as MainWindowViewModel;

  protected override void OnDataContextChanged(EventArgs e)
  {
    base.OnDataContextChanged(e);
    Follow();
  }

  protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
  {
    base.OnAttachedToVisualTree(e);
    Follow();
  }

  // Only while the button is in a window: the search screen can be rebuilt, and the button left over from before would take
  // a press in the new button's list for one elsewhere and close it.
  private void Follow()
  {
    Unfollow();
    if (this.IsAttachedToVisualTree() && DataContext is QuickFilterViewModel filter)
    {
      _filter = filter;
      filter.Panel.PropertyChanged += OnPanelChanged;
      _outsidePress = new OutsidePressWatcher(ListCard, filter.Panel, () => filter.Panel.Dismiss());
      UpdateList();
    }
  }

  protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
  {
    base.OnDetachedFromVisualTree(e);
    _filter?.Panel.Dismiss();
    Unfollow();
  }

  private void Unfollow()
  {
    if (_filter is not null)
    {
      _filter.Panel.PropertyChanged -= OnPanelChanged;
      _filter = null;
    }

    _outsidePress?.Stop();
    _outsidePress = null;
    ListPopup.IsOpen = false;
    ListScroll.Content = null;
  }

  private void OnPanelChanged(object? sender, PropertyChangedEventArgs e)
  {
    if (e.PropertyName == nameof(SidePanelState.IsOpen))
    {
      UpdateList();
    }
  }

  private void UpdateList()
  {
    bool open = _filter?.Panel.IsOpen == true;
    FollowFocus(null);
    if (open && _filter is { } filter)
    {
      Control list = CreateList(filter.Kind);
      list.DataContext = Main;
      if (filter.Kind != SearchFilterKind.Uploaded)
      {
        // The date pickers need the arrow keys themselves.
        PickerKeys.Attach(list);
      }

      ListScroll.Content = list;
    }

    ListPopup.IsOpen = open;
    _outsidePress?.Update();
    if (open)
    {
      Dispatcher.UIThread.Post(FocusFirst, DispatcherPriority.Input);
    }
    else
    {
      ListScroll.Content = null;
    }
  }

  private static UserControl CreateList(SearchFilterKind kind) => kind switch
  {
    SearchFilterKind.DocumentType => new DocumentTypeFilter(),
    SearchFilterKind.Tag => new TagFilter(),
    SearchFilterKind.Status => new StatusFilter(),
    SearchFilterKind.AssignedTo => new AssigneeFilter(),
    SearchFilterKind.Uploaded => new DateFilter(),
    SearchFilterKind.UploadedBy => new UploaderFilter(),
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This filter has no quick button."),
  };

  // The Find box, or the first option (not the tags' All / Any switch above them); an empty list keeps the focus on the card, so Escape works.
  private void FocusFirst()
  {
    if (_filter?.Panel.IsOpen == true && !ListCard.IsKeyboardFocusWithin)
    {
      (FocusableOptions().FirstOrDefault(c => !c.Classes.Contains("tagMode")) ?? ListCard).Focus();
    }
  }

  private IEnumerable<Control> FocusableOptions() =>
    ListScroll.GetVisualDescendants().OfType<Control>().Where(c => c is TextBox or Button && c.Focusable && c.IsEffectivelyVisible && c.IsEffectivelyEnabled);

  private void OnListGotFocus(object? sender, RoutedEventArgs e) => FollowFocus(e.Source as Control);

  private void FollowFocus(Control? focused)
  {
    if (_focused is not null)
    {
      _focused.DetachedFromVisualTree -= OnFocusedRowRemoved;
    }

    _focused = focused;
    if (_focused is not null)
    {
      _focused.DetachedFromVisualTree += OnFocusedRowRemoved;
    }
  }

  // The focus was moved away. A removed row also loses the focus, just before it is detached, so this waits.
  private void OnListLostFocus(object? sender, RoutedEventArgs e) =>
    Dispatcher.UIThread.Post(
      () =>
      {
        if (_focused?.IsFocused == false)
        {
          FollowFocus(null);
        }
      },
      DispatcherPriority.Loaded);

  // New counts can move or replace the focused row, which would give the focus to the button. It goes back to the same
  // option, or stays in the list, once the rows are laid out again.
  private void OnFocusedRowRemoved(object? sender, VisualTreeAttachmentEventArgs e)
  {
    object? option = _focused?.DataContext;
    FollowFocus(null);
    Dispatcher.UIThread.Post(
      () =>
      {
        if (_filter?.Panel.IsOpen == true)
        {
          (FocusableOptions().FirstOrDefault(c => ReferenceEquals(c.DataContext, option)) ?? ListCard).Focus();
        }
      },
      DispatcherPriority.Loaded);
  }

  private void OnClearClick(object? sender, RoutedEventArgs e)
  {
    Main?.Search.ClearQuickFilterCommand.Execute(_filter);
    OpenButton.Focus();
  }

  private void OnKeyDown(object? sender, KeyEventArgs e)
  {
    if (e.Key == Key.Escape && !e.Handled && _filter?.Panel.Dismiss() == true)
    {
      OpenButton.Focus();
      e.Handled = true;
    }
  }
}