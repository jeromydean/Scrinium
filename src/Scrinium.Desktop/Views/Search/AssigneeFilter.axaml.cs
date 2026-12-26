using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Search;

/// <summary>The Assigned to check boxes (WORK-1), in the filter overlay and the quick filter row. Its data context is a <see cref="Client.ViewModels.MainWindowViewModel"/>.</summary>
public sealed partial class AssigneeFilter : UserControl
{
  public AssigneeFilter()
  {
    InitializeComponent();
  }
}