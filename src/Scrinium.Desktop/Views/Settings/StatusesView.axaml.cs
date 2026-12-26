using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Settings;

/// <summary>Settings → Statuses (WORK-1). Its data context is a <see cref="Client.ViewModels.StatusListViewModel"/>.</summary>
public sealed partial class StatusesView : UserControl
{
  public StatusesView()
  {
    InitializeComponent();
  }
}