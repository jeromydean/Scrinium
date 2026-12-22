using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Scrinium.Desktop.Docking;

/// <summary>
/// The context menu of a tab in the dock (UI-19), in place of Dock's. Registered in <c>App.axaml</c>
/// under Dock's resource key, one per tab strip item. Its entries are built each time it opens, from
/// the tab's <see cref="DocumentTab.Menu"/>, so they follow where the tab is now. The search tab
/// has no menu.
/// </summary>
public sealed class DocumentTabMenu : ContextMenu
{
  // The control the menu is attached to (Dock's tab body). While the menu opens, neither its data
  // context nor its placement target is set yet, so the tab is read from this control.
  private Control? _attachedTo;

  static DocumentTabMenu()
  {
    ContextMenuProperty.Changed.AddClassHandler<Control>((control, e) =>
    {
      if (e.NewValue is DocumentTabMenu menu)
      {
        menu._attachedTo = control;
      }
    });
  }

  public DocumentTabMenu()
  {
    Opening += OnOpening;
  }

  protected override Type StyleKeyOverride => typeof(ContextMenu);

  private void OnOpening(object? sender, CancelEventArgs e)
  {
    if (_attachedTo?.DataContext is not DocumentTab { Menu: { } menu } tab)
    {
      e.Cancel = true;
      return;
    }

    ItemsSource = menu.EntriesFor(tab).Select(entry => CreateItem(menu, tab, entry)).ToList();
  }

  private static MenuItem CreateItem(ITabMenu menu, DocumentTab tab, TabMenuEntry entry)
  {
    MenuItem item = new() { Header = entry.Header, Name = entry.Name, IsEnabled = entry.IsEnabled };
    item.Click += (object? sender, RoutedEventArgs e) => menu.Run(tab, entry.Action);
    return item;
  }
}