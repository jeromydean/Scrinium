using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;

namespace Scrinium.API.Metadata;

/// <summary>
/// Keeps the tag, document type and status lists in memory for search responses (POC-5): the index holds ids, and the API
/// resolves their names here. A copy is at most <see cref="MaxAge"/> old, and is dropped at once when a
/// definition changes in this process (<see cref="Invalidate"/>). Another API instance's change shows within <see cref="MaxAge"/>.
/// </summary>
public sealed class ListNameCache
{
  /// <summary>How old a copy may get before it is read again.</summary>
  public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(30);

  private readonly TimeProvider _timeProvider;
  private Snapshot? _snapshot;

  /// <summary>Creates the cache.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> is null.</exception>
  public ListNameCache(TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(timeProvider);
    _timeProvider = timeProvider;
  }

  /// <summary>Returns the names, reading the lists when the copy is missing or too old.</summary>
  /// <exception cref="ArgumentNullException">A repository is null.</exception>
  public async Task<ListNames> GetAsync(ITagRepository tags, IDocumentTypeRepository documentTypes, IStatusRepository statuses, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(tags);
    ArgumentNullException.ThrowIfNull(documentTypes);
    ArgumentNullException.ThrowIfNull(statuses);
    DateTimeOffset now = _timeProvider.GetUtcNow();
    Snapshot? current = Volatile.Read(ref _snapshot);
    if (current is not null && now - current.ReadAt < MaxAge)
    {
      return current.Names;
    }

    IReadOnlyList<Tag> allTags = await tags.ListAsync(includeArchived: true, ct);
    IReadOnlyList<DocumentType> allTypes = await documentTypes.ListAsync(includeArchived: true, ct);
    IReadOnlyList<Status> allStatuses = await statuses.ListAsync(includeArchived: true, ct);
    ListNames names = new(allTags.ToDictionary(t => t.Id), allTypes.ToDictionary(t => t.Id)) { Statuses = allStatuses.ToDictionary(s => s.Id) };
    Volatile.Write(ref _snapshot, new Snapshot(names, now));
    return names;
  }

  /// <summary>Drops the copy, so the next read sees a definition change made in this process.</summary>
  public void Invalidate() => Volatile.Write(ref _snapshot, null);

  private sealed record Snapshot(ListNames Names, DateTimeOffset ReadAt);
}