using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Help;

/// <summary>About Scrinium (HELP-1): the version, the license and the third-party notices, listed when it opens.</summary>
public sealed partial class AboutWindow : Window
{
  public AboutWindow()
  {
    InitializeComponent();
  }

  protected override void OnOpened(EventArgs e)
  {
    base.OnOpened(e);
    if (DataContext is HelpViewModel help)
    {
      help.LoadNoticesCommand.Execute(null);
    }
  }

  protected override void OnKeyDown(KeyEventArgs e)
  {
    base.OnKeyDown(e);
    if (!e.Handled && e.Key == Key.Escape)
    {
      Close();
      e.Handled = true;
    }
  }

  private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}