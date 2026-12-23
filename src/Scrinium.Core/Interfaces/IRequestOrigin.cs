using Scrinium.Core.Audit;

namespace Scrinium.Core.Interfaces;

/// <summary>
/// Who is doing the current work and from where (AUDIT-0): in the API, the caller of the request (or the
/// API's own system actor outside a request); in background processes, the process's system actor.
/// Every outbox event records it.
/// </summary>
public interface IRequestOrigin
{
  /// <summary>The actor of the current work.</summary>
  Task<Actor> GetActorAsync(CancellationToken ct = default);
}