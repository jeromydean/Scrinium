using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Search;

/// <summary>The upload presets, the date range and the uploads histogram (UI-46), in the filter overlay and the quick filter row. Its data context is a <see cref="Client.ViewModels.MainWindowViewModel"/>.</summary>
public sealed partial class UploadedFilter : UserControl
{
  public UploadedFilter()
  {
    InitializeComponent();
    CalendarKeys.KeepEscape(FilterUploadedFrom);
    CalendarKeys.KeepEscape(FilterUploadedTo);
  }
}