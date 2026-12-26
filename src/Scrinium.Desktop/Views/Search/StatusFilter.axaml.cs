using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Search;

/// <summary>The status categories and statuses (WORK-1), in the filter overlay and the quick filter row. Its data context is a <see cref="Client.ViewModels.MainWindowViewModel"/>.</summary>
public sealed partial class StatusFilter : UserControl
{
  public StatusFilter()
  {
    InitializeComponent();
  }
}