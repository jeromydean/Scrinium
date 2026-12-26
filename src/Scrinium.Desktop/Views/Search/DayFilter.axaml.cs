using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Search;

/// <summary>One date's choices and range (WORK-1). Its data context is a <see cref="Client.ViewModels.DayFilterViewModel"/>.</summary>
public sealed partial class DayFilter : UserControl
{
  public DayFilter()
  {
    InitializeComponent();
    CalendarKeys.KeepEscape(DayFrom);
    CalendarKeys.KeepEscape(DayTo);
  }
}