using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// The search's filter panel (UI-17). Its data context is a <see cref="MainWindowViewModel"/>. The
/// code-behind applies a changed text filter when its box loses the focus, and keeps the Escape that closes a calendar
/// from closing the panel too (UI-38).
/// </summary>
public sealed partial class FilterPanel : UserControl
{
  public FilterPanel()
  {
    InitializeComponent();
    FilterDocumentNumberBox.LostFocus += OnTextFilterLostFocus;
    FilterAuthorBox.LostFocus += OnTextFilterLostFocus;
    FilterFileNameBox.LostFocus += OnTextFilterLostFocus;
    foreach (CalendarDatePicker picker in (CalendarDatePicker[])[FilterUploadedFrom, FilterUploadedTo, FilterCreatedFrom, FilterCreatedTo])
    {
      KeepEscapeInCalendar(picker);
    }
  }

  // The picker closes its calendar on Escape but doesn't mark the key handled.
  private static void KeepEscapeInCalendar(CalendarDatePicker picker)
  {
    bool wasOpen = false;
    picker.AddHandler(KeyDownEvent, (_, e) => wasOpen = e.Key == Key.Escape && picker.IsDropDownOpen, RoutingStrategies.Tunnel);
    picker.AddHandler(KeyDownEvent, (_, e) =>
    {
      if (wasOpen && e.Key == Key.Escape)
      {
        picker.IsDropDownOpen = false;
        e.Handled = true;
      }
    }, RoutingStrategies.Bubble);
  }

  private void OnTextFilterLostFocus(object? sender, RoutedEventArgs e)
  {
    if (DataContext is MainWindowViewModel viewModel)
    {
      viewModel.Search.ApplyTextFiltersCommand.Execute(null);
    }
  }
}