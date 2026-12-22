namespace Scrinium.Client.Viewing;

/// <summary>
/// Keeps the most recently used page PDFs (or thumbnails), by sheet id. When full, adding one drops
/// the one used longest ago. Not thread-safe: callers use it from one thread or under a lock.
/// </summary>
public sealed class PageCache
{
  private readonly int _capacity;
  private readonly Dictionary<Guid, LinkedListNode<KeyValuePair<Guid, byte[]>>> _entries = new();

  // Most recently used first.
  private readonly LinkedList<KeyValuePair<Guid, byte[]>> _order = new();

  /// <summary>Creates a cache for at most <paramref name="capacity"/> pages.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is below 1.</exception>
  public PageCache(int capacity)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
    _capacity = capacity;
  }

  /// <summary>How many pages are kept.</summary>
  public int Count => _entries.Count;

  /// <summary><c>true</c> when the page is kept. Does not count as a use.</summary>
  public bool Contains(Guid sheetId) => _entries.ContainsKey(sheetId);

  /// <summary>Returns a kept page and marks it as the most recently used.</summary>
  /// <returns><c>true</c> when the page was kept.</returns>
  public bool TryGet(Guid sheetId, out byte[] pdf)
  {
    if (_entries.TryGetValue(sheetId, out LinkedListNode<KeyValuePair<Guid, byte[]>>? node))
    {
      _order.Remove(node);
      _order.AddFirst(node);
      pdf = node.Value.Value;
      return true;
    }

    pdf = [];
    return false;
  }

  /// <summary>Keeps a page as the most recently used, dropping the least recently used page when full.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="pdf"/> is null.</exception>
  public void Add(Guid sheetId, byte[] pdf)
  {
    ArgumentNullException.ThrowIfNull(pdf);

    if (_entries.TryGetValue(sheetId, out LinkedListNode<KeyValuePair<Guid, byte[]>>? existing))
    {
      _order.Remove(existing);
      _entries.Remove(sheetId);
    }
    else if (_entries.Count >= _capacity && _order.Last is { } oldest)
    {
      _order.RemoveLast();
      _entries.Remove(oldest.Value.Key);
    }

    _entries[sheetId] = _order.AddFirst(new KeyValuePair<Guid, byte[]>(sheetId, pdf));
  }

  /// <summary>Drops every page.</summary>
  public void Clear()
  {
    _entries.Clear();
    _order.Clear();
  }
}