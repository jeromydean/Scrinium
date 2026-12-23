using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Settings;

/// <summary>Settings → Document types (POC-5). Its data context is a <see cref="Client.ViewModels.DocumentTypeListViewModel"/>.</summary>
public sealed partial class DocumentTypesView : UserControl
{
  public DocumentTypesView()
  {
    InitializeComponent();
  }
}