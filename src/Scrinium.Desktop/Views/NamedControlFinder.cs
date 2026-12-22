using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace Scrinium.Desktop.Views;

/// <summary>
/// Finds a control by its <c>x:Name</c> anywhere under a root, crossing the name scopes of user
/// controls (<see cref="INameScope"/> lookups such as <c>FindControl</c> stop at them). Used by the
/// UI tests and the UI live check, now that the main window is split into views (UI-16).
/// </summary>
public static class NamedControlFinder
{
  /// <summary>
  /// Returns the one control named <paramref name="name"/> in <paramref name="root"/>'s logical tree
  /// (the root included).
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="root"/> is <c>null</c>.</exception>
  /// <exception cref="ArgumentException"><paramref name="name"/> is empty.</exception>
  /// <exception cref="InvalidOperationException">
  /// No control has the name, more than one has it, or the one that has it is not a <typeparamref name="T"/>.
  /// </exception>
  public static T Find<T>(Control root, string name)
    where T : Control
  {
    ArgumentNullException.ThrowIfNull(root);
    ArgumentException.ThrowIfNullOrWhiteSpace(name);

    List<Control> matches = [.. root.GetSelfAndLogicalDescendants().OfType<Control>().Where(c => c.Name == name)];
    if (matches.Count == 0)
    {
      throw new InvalidOperationException($"No control named {name}.");
    }

    if (matches.Count > 1)
    {
      throw new InvalidOperationException($"{matches.Count} controls are named {name}; names must be unique.");
    }

    return matches[0] as T
      ?? throw new InvalidOperationException($"The control named {name} is a {matches[0].GetType().Name}, not a {typeof(T).Name}.");
  }
}