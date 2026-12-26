using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Search;

/// <summary>The Uploaded by check boxes (UI-46), in the filter overlay and the quick filter row. Its data context is a <see cref="Client.ViewModels.MainWindowViewModel"/>.</summary>
public sealed partial class UploaderFilter : UserControl
{
  public UploaderFilter()
  {
    InitializeComponent();
  }
}