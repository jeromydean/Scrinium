using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Uploads;

/// <summary>
/// The uploads pane (UI-16, until UI-20 replaces it): the drop zone and this session's uploads. Its
/// data context is a <see cref="Client.ViewModels.MainWindowViewModel"/>.
/// </summary>
public sealed partial class UploadsPaneView : UserControl
{
  public UploadsPaneView()
  {
    InitializeComponent();
  }
}