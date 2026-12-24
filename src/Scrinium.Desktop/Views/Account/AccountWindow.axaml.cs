using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views.Account;

/// <summary>
/// My account (UI-33): asks the API again when it opens, puts the details on the clipboard, and closes with Esc,
/// Close, a sign-out or the end of the session.
/// </summary>
public sealed partial class AccountWindow : Window
{
  private AccountViewModel? _account;

  public AccountWindow()
  {
    InitializeComponent();
  }

  protected override void OnOpened(EventArgs e)
  {
    base.OnOpened(e);
    if (DataContext is AccountViewModel account)
    {
      _account = account;
      account.Cleared += OnCleared;
      account.LoadCommand.Execute(null);
    }
  }

  protected override void OnClosed(EventArgs e)
  {
    if (_account is not null)
    {
      _account.Cleared -= OnCleared;
      _account.OnWindowClosed();
      _account = null;
    }

    base.OnClosed(e);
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

  /// <summary>Puts the account's details on the clipboard (the Copy details button).</summary>
  public async Task CopyDetailsAsync()
  {
    if (DataContext is AccountViewModel { HasProfile: true } account && Clipboard is IClipboard clipboard)
    {
      await clipboard.SetTextAsync(account.DetailsText);
      account.MarkCopied();
    }
  }

  private void OnCleared(object? sender, EventArgs e) => Close();

  private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

  // async void: an event handler.
  private async void OnCopyClick(object? sender, RoutedEventArgs e) => await CopyDetailsAsync();
}