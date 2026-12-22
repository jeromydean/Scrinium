using Avalonia.Controls;

namespace Scrinium.Desktop.Docking;

/// <summary>
/// A dockable that owns its view (DOCK-1): the view is created once and lives as long as the
/// dockable, whatever the dock does with its tab. <see cref="DockableViewTemplate"/> shows it through
/// a <see cref="DockableViewHost"/>.
/// </summary>
public interface IDockableView
{
  /// <summary>The dockable's one view; created on first use.</summary>
  Control View { get; }
}