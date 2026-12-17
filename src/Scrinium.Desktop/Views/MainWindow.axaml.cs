using Avalonia.Controls;

namespace Scrinium.Desktop.Views;

/// <summary>The main window. Its data context is a <see cref="Client.ViewModels.MainWindowViewModel"/>.</summary>
public sealed partial class MainWindow : Window
{
  public MainWindow()
  {
    InitializeComponent();
  }
}