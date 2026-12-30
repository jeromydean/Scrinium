using System.Windows.Input;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.Views;

/// <summary>
/// The menu of every clickable value (SEARCH-23): "Show only Receipt" and "Leave out Receipt". One handler serves every button
/// whose command parameter is a <see cref="FilterLink"/> and makes the menu when it is asked for, so rows that are recycled
/// while scrolling carry none.
/// </summary>
public static class FilterLinkMenu
{
  private const double MaxTextWidth = 360;

  private static bool _registered;

  /// <summary>Starts serving the menu, once per process.</summary>
  public static void Register()
  {
    if (_registered)
    {
      return;
    }

    _registered = true;
    Control.ContextRequestedEvent.AddClassHandler<Button>(OnContextRequested);
    InputElement.PointerPressedEvent.AddClassHandler<Button>(OnPointerPressed);
  }

  // A right press on a value is only for its menu; the list would select the row, which opens its preview.
  private static void OnPointerPressed(Button button, PointerPressedEventArgs e)
  {
    if (button.CommandParameter is FilterLink && e.GetCurrentPoint(button).Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
    {
      e.Handled = true;
    }
  }

  private static void OnContextRequested(Button button, ContextRequestedEventArgs e)
  {
    if (e.Handled || button.CommandParameter is not FilterLink link || button.Command is not { } command)
    {
      return;
    }

    MenuFlyout menu = new();
    menu.Items.Add(Item("FilterLinkOnly", link.OnlyText, command, link with { Action = FilterLinkAction.Only }));
    menu.Items.Add(Item("FilterLinkLeaveOut", link.LeaveOutText, command, link with { Action = FilterLinkAction.LeaveOut }));
    menu.ShowAt(button, showAtPointer: e.TryGetPosition(button, out _));
    e.Handled = true;
  }

  // The text is a TextBlock: a string header would take an underscore in a name for an access key.
  private static MenuItem Item(string name, string text, ICommand command, FilterLink link)
  {
    MenuItem item = new()
    {
      Name = name,
      Header = new TextBlock { Text = text, MaxWidth = MaxTextWidth, TextTrimming = TextTrimming.CharacterEllipsis },
      Command = command,
      CommandParameter = link,
    };
    AutomationProperties.SetName(item, text);
    return item;
  }
}