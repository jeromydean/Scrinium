using Scrinium.Core.Uploads;

namespace Scrinium.Core.Interfaces;

/// <summary>Tells how far the search index has caught up (UI-29, API-2; later ADMIN-1 reads it too).</summary>
public interface IIndexStatusService
{
  /// <summary>Returns the current status. Cheap: implementations may answer from a short cache.</summary>
  Task<IndexStatus> GetAsync(CancellationToken ct = default);
}