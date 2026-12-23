using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Scrinium.Desktop.Views;

/// <summary>
/// The "what changes" notice (POC-5b); its data context is a <see cref="Client.ViewModels.AccessTagNoticeViewModel"/>.
/// The confirm button takes the focus when the notice is shown, so Enter confirms and Esc cancels at once.
/// </summary>
public sealed partial class AccessTagNoticePanel : UserControl
{
  public AccessTagNoticePanel()
  {
    InitializeComponent();
  }

  protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
  {
    base.OnAttachedToVisualTree(e);
    Dispatcher.UIThread.Post(() => AccessTagNoticeConfirm.Focus(), DispatcherPriority.Input);
  }
}