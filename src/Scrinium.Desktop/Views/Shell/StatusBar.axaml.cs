using Avalonia.Controls;

namespace Scrinium.Desktop.Views.Shell;

/// <summary>The status bar (UI-16). Its data context is the main window's view model.</summary>
public sealed partial class StatusBar : UserControl
{
  public StatusBar()
  {
    InitializeComponent();
  }
}