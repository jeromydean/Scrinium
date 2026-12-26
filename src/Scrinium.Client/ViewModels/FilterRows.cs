using System.Collections.ObjectModel;

namespace Scrinium.Client.ViewModels;

/// <summary>Changes the rows of a filter list.</summary>
internal static class FilterRows
{
  /// <summary>
  /// Makes <paramref name="target"/> hold exactly <paramref name="items"/>, changing only what differs: a row that stays keeps
  /// its control, and with it the keyboard focus (UI-46).
  /// </summary>
  public static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
  {
    List<T> wanted = items.ToList();
    for (int i = target.Count - 1; i >= 0; i--)
    {
      if (!wanted.Contains(target[i]))
      {
        target.RemoveAt(i);
      }
    }

    for (int i = 0; i < wanted.Count; i++)
    {
      int current = target.IndexOf(wanted[i]);
      if (current < 0)
      {
        target.Insert(i, wanted[i]);
      }
      else if (current != i)
      {
        target.Move(current, i);
      }
    }
  }
}