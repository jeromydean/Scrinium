namespace Scrinium.Desktop.LiveCheck;

/// <summary>
/// Finds the processes an app started, directly or through its children: the web view's browser,
/// renderer and GPU processes belong to the app's memory (DOCK-1). Pure.
/// </summary>
public static class ProcessTree
{
  /// <summary>
  /// <paramref name="rootId"/> and every process below it in <paramref name="processes"/>. A process
  /// whose id was reused (a loop of parents) is counted once.
  /// </summary>
  public static IReadOnlySet<int> WithDescendants(IEnumerable<ProcessLink> processes, int rootId)
  {
    ArgumentNullException.ThrowIfNull(processes);
    ILookup<int, int> children = processes.Where(p => p.Id != p.ParentId).ToLookup(p => p.ParentId, p => p.Id);
    HashSet<int> found = [rootId];
    Queue<int> pending = new([rootId]);
    while (pending.TryDequeue(out int parent))
    {
      foreach (int child in children[parent])
      {
        if (found.Add(child))
        {
          pending.Enqueue(child);
        }
      }
    }

    return found;
  }
}