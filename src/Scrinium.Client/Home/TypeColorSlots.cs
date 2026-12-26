namespace Scrinium.Client.Home;

/// <summary>
/// Keeps each document type's chart colour while the app runs (UI-23a): a refresh that changes the ranking doesn't
/// recolour a type that stays, and a type that comes back gets its old colour when that is free.
/// </summary>
public sealed class TypeColorSlots
{
  private readonly Dictionary<Guid, int> _slots = [];
  private HashSet<Guid> _shown = [];

  /// <summary>Returns the colour of each of <paramref name="typeIds"/> (at most <see cref="WeeklyTypeChart.TopTypeCount"/>), all different.</summary>
  /// <exception cref="ArgumentOutOfRangeException">There are more types than colours.</exception>
  public IReadOnlyList<int> Assign(IReadOnlyList<Guid> typeIds)
  {
    ArgumentNullException.ThrowIfNull(typeIds);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(typeIds.Count, WeeklyTypeChart.TopTypeCount);
    HashSet<int> taken = [];
    HashSet<Guid> placed = [];

    // Types that stay come first, then those that were shown before; only then do new ones take what is free.
    foreach (Guid id in typeIds.Where(_shown.Contains).Concat(typeIds.Where(id => !_shown.Contains(id))))
    {
      if (_slots.TryGetValue(id, out int slot) && taken.Add(slot))
      {
        placed.Add(id);
      }
    }

    foreach (Guid id in typeIds.Where(id => !placed.Contains(id)))
    {
      int free = Enumerable.Range(0, WeeklyTypeChart.TopTypeCount).First(taken.Add);
      _slots[id] = free;
    }

    _shown = [.. typeIds];
    return typeIds.Select(id => _slots[id]).ToList();
  }

  /// <summary>Forgets every colour (sign-out).</summary>
  public void Clear()
  {
    _slots.Clear();
    _shown = [];
  }
}