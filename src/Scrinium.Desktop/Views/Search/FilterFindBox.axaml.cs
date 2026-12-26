using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Search;

/// <summary>The "Find" box over a long filter list (UI-46). Its data context is a <see cref="Client.ViewModels.FilterFind"/>.</summary>
public sealed partial class FilterFindBox : UserControl
{
  public FilterFindBox()
  {
    InitializeComponent();
  }
}