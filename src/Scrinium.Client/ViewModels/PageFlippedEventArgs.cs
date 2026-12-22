namespace Scrinium.Client.ViewModels;

/// <summary>The user moved a document to another page (<see cref="DocumentViewModel.PageFlipped"/>, UI-19).</summary>
/// <param name="delta">How many pages it moved: positive forward, negative back, never 0.</param>
public sealed class PageFlippedEventArgs(int delta) : EventArgs
{
  /// <summary>How many pages it moved: positive forward, negative back, never 0.</summary>
  public int Delta { get; } = delta;
}