using Avalonia.Controls;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Search;

/// <summary>The search's preview pane (UI-17). Its data context is a <see cref="MainWindowViewModel"/>.</summary>
public sealed partial class PreviewPane : UserControl
{
  public PreviewPane()
  {
    InitializeComponent();
  }
}