using Avalonia;
using Avalonia.Controls;

namespace Scrinium.Desktop.Docking;

/// <summary>
/// The light control the dock's template builds for a dockable, each time it builds one (DOCK-1).
/// The host that is attached to the visual tree claims the dockable's one view, taking it from the
/// host that had it; a host that is detached lets it go. So the dock can build, drop and rebuild a
/// tab's content as it likes (tab switches, splits, floating windows, Dock's deferred content) while
/// the view, and the web view inside it, is never created again.
/// </summary>
public sealed class DockableViewHost : Decorator
{
  /// <param name="dockable">The dockable whose view this host shows.</param>
  /// <exception cref="ArgumentNullException"><paramref name="dockable"/> is null.</exception>
  public DockableViewHost(IDockableView dockable)
  {
    ArgumentNullException.ThrowIfNull(dockable);
    Dockable = dockable;
  }

  /// <summary>The dockable whose view this host shows.</summary>
  public IDockableView Dockable { get; }

  protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
  {
    base.OnAttachedToVisualTree(e);
    Control view = Dockable.View;
    if (view.Parent is DockableViewHost other && !ReferenceEquals(other, this))
    {
      other.Child = null;
    }

    if (!ReferenceEquals(Child, view))
    {
      Child = view;
    }
  }

  protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
  {
    base.OnDetachedFromVisualTree(e);
    if (ReferenceEquals(Child, Dockable.View))
    {
      Child = null;
    }
  }
}