using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Documents;

/// <summary>The inspector's Details content (UI-14); its data context is an <see cref="Client.ViewModels.InspectorViewModel"/>.</summary>
public sealed partial class InspectorDetailsView : UserControl
{
  public InspectorDetailsView()
  {
    InitializeComponent();
  }
}