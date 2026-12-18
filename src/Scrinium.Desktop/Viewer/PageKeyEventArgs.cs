namespace Scrinium.Desktop.Viewer;

/// <summary>A navigation key pressed while the web page had the keyboard focus.</summary>
/// <param name="key">The DOM <c>KeyboardEvent.key</c> value, e.g. <c>ArrowRight</c>.</param>
public sealed class PageKeyEventArgs(string key) : EventArgs
{
  /// <summary>The DOM <c>KeyboardEvent.key</c> value.</summary>
  public string Key { get; } = key;
}