using Avalonia.Controls;
using Avalonia.Interactivity;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Search;

/// <summary>
/// The search's filter panel (UI-17). Its data context is a <see cref="MainWindowViewModel"/>. The
/// code-behind only applies a changed text filter when its box loses the focus.
/// </summary>
public sealed partial class FilterPanel : UserControl
{
  public FilterPanel()
  {
    InitializeComponent();
    FilterDocumentNumberBox.LostFocus += OnTextFilterLostFocus;
    FilterAuthorBox.LostFocus += OnTextFilterLostFocus;
    FilterFileNameBox.LostFocus += OnTextFilterLostFocus;
  }

  private void OnTextFilterLostFocus(object? sender, RoutedEventArgs e)
  {
    if (DataContext is MainWindowViewModel viewModel)
    {
      viewModel.Search.ApplyTextFiltersCommand.Execute(null);
    }
  }
}