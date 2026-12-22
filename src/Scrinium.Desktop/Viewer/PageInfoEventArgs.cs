using Scrinium.Client.Viewing;

namespace Scrinium.Desktop.Viewer;

/// <summary>The page viewer drew the current page (see <see cref="PageInfoMessage"/>).</summary>
/// <param name="info">What it reported.</param>
public sealed class PageInfoEventArgs(PageInfo info) : EventArgs
{
  /// <summary>What the page viewer reported.</summary>
  public PageInfo Info { get; } = info;
}