using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Search;

/// <summary>The tag toggle chips (UI-46), in the filter overlay and the quick filter row. Its data context is a <see cref="Client.ViewModels.MainWindowViewModel"/>.</summary>
public sealed partial class TagFilter : UserControl
{
  public TagFilter()
  {
    InitializeComponent();
  }
}