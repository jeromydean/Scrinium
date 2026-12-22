using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace Scrinium.Desktop.Docking;

/// <summary>
/// The data template for dockables that own their view (<see cref="IDockableView"/>): it builds a new
/// <see cref="DockableViewHost"/> each time (DOCK-1). Registered at application level in
/// <c>App.axaml</c>, because a template registered on the main window's dock doesn't reach floating
/// windows.
/// </summary>
public sealed class DockableViewTemplate : IDataTemplate
{
  /// <inheritdoc />
  public bool Match(object? data) => data is IDockableView;

  /// <inheritdoc />
  public Control? Build(object? param) => param is IDockableView dockable ? new DockableViewHost(dockable) : null;
}