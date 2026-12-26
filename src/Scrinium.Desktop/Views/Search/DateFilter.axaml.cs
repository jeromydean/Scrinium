using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Search;

/// <summary>The quick filter row's Date list (WORK-1): one of the dates and its choices. Its data context is a <see cref="Client.ViewModels.MainWindowViewModel"/>.</summary>
public sealed partial class DateFilter : UserControl
{
  public DateFilter()
  {
    InitializeComponent();
  }
}