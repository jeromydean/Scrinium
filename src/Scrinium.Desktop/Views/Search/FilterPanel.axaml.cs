using Avalonia.Controls;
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
    FilterFileNameBox.LostFocus += OnTextFilterLostFocus;
    CalendarKeys.KeepEscape(FilterCreatedFrom);
    CalendarKeys.KeepEscape(FilterCreatedTo);
  }

  private void OnTextFilterLostFocus(object? sender, RoutedEventArgs e)
  {
    if (DataContext is MainWindowViewModel viewModel)
    {
      viewModel.Search.ApplyTextFiltersCommand.Execute(null);
    }
  }
}