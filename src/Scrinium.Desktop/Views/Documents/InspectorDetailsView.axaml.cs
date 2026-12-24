using Avalonia.Controls;
using Avalonia.Interactivity;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Documents;

/// <summary>The inspector's Details content (UI-14); its data context is an <see cref="InspectorViewModel"/>.</summary>
public sealed partial class InspectorDetailsView : UserControl
{
  public InspectorDetailsView()
  {
    InitializeComponent();
  }

  private void OnOpenMetadataClick(object? sender, RoutedEventArgs e)
  {
    if (DataContext is InspectorViewModel inspector && TopLevel.GetTopLevel(this) is Window window)
    {
      FileMetadataWindow.Open(window, inspector);
    }
  }
}