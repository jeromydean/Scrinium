using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Search;

/// <summary>The document type check boxes (UI-46), in the filter overlay and the quick filter row. Its data context is a <see cref="Client.ViewModels.MainWindowViewModel"/>.</summary>
public sealed partial class DocumentTypeFilter : UserControl
{
  public DocumentTypeFilter()
  {
    InitializeComponent();
  }
}