namespace Scrinium.Desktop.Docking;

/// <summary>What a document tab's menu (<see cref="DocumentTabMenu"/>, UI-19) shows and does.</summary>
public interface ITabMenu
{
  /// <summary>Returns the menu's entries for a tab, as it is now.</summary>
  /// <param name="tab">The tab.</param>
  IReadOnlyList<TabMenuEntry> EntriesFor(DocumentTab tab);

  /// <summary>Carries out an entry.</summary>
  /// <param name="tab">The tab.</param>
  /// <param name="action">The entry's action.</param>
  void Run(DocumentTab tab, TabMenuAction action);
}