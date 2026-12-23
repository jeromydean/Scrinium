using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Settings;

/// <summary>Settings → Access tags (POC-5b). Its data context is an <see cref="Client.ViewModels.AccessTagListViewModel"/>.</summary>
public sealed partial class AccessTagsView : UserControl
{
  public AccessTagsView()
  {
    InitializeComponent();
  }
}