using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Views.Documents;

/// <summary>
/// The inspector's Details content (UI-14); its data context is an <see cref="InspectorViewModel"/>. A picker's text box
/// has the keyboard focus when the picker opens (UI-31), and an added date's box when its row appears (WORK-1).
/// </summary>
public sealed partial class InspectorDetailsView : UserControl
{
  public InspectorDetailsView()
  {
    InitializeComponent();
    AddTagPopup.Opened += (_, _) => AddTagPicker.FocusFilter();
    DocumentTypePopup.Opened += (_, _) => PickerKeys.FocusWhenOpen(DocumentTypeFilterBox);
    StatusPopup.Opened += (_, _) => PickerKeys.FocusWhenOpen(StatusFilterBox);
    AssigneePopup.Opened += (_, _) => AssigneePickerPanel.FocusFilter();
    AddRowPopup.Opened += (_, _) => Dispatcher.UIThread.Post(FocusFirstAddable, DispatcherPriority.Input);
    PickerKeys.Attach(DocumentTypePicker);
    PickerKeys.Attach(StatusPicker);
    PickerKeys.Attach(AddRowList);
  }

  private DocumentPropertiesViewModel? Properties => (DataContext as InspectorViewModel)?.Properties;

  private void OnOpenMetadataClick(object? sender, RoutedEventArgs e)
  {
    if (DataContext is InspectorViewModel inspector && TopLevel.GetTopLevel(this) is Window window)
    {
      FileMetadataWindow.Open(window, inspector);
    }
  }

  private void OnAddRowClick(object? sender, RoutedEventArgs e) => AddRowPopup.IsOpen = true;

  // The row, and with it the button the list opens at, is laid out first.
  private void OnAddAssigneeClick(object? sender, RoutedEventArgs e)
  {
    AddRowPopup.IsOpen = false;
    Properties?.OpenAssigneePickerCommand.Execute(null);
  }

  private void OnAddDayClick(object? sender, RoutedEventArgs e)
  {
    AddRowPopup.IsOpen = false;
    if ((sender as Control)?.DataContext is DocumentDayItem day)
    {
      Properties?.AddDayCommand.Execute(day);
      Dispatcher.UIThread.Post(
        () => DayRows.GetVisualDescendants().OfType<CalendarDatePicker>().FirstOrDefault(p => ReferenceEquals(p.DataContext, day))?.Focus(),
        DispatcherPriority.Input);
    }
  }

  private void OnDayPickerLoaded(object? sender, RoutedEventArgs e)
  {
    if (sender is CalendarDatePicker { Tag: null } picker)
    {
      // Once per box: it loads again when its tab is shown again.
      picker.Tag = this;
      CalendarKeys.KeepEscape(picker);
    }
  }

  private void FocusFirstAddable() =>
    AddRowList.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible)?.Focus();
}