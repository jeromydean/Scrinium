using Scrinium.Core.Health;

namespace Scrinium.API.Endpoints;

/// <summary>The jobs at one processing stage (ADMIN-1).</summary>
/// <param name="Stage">The stage, e.g. <c>split</c>.</param>
/// <param name="Waiting">Due and not held by a processing worker.</param>
/// <param name="Running">Held by a processing worker.</param>
/// <param name="BackingOff">Not due yet: a retry's wait, or waiting for another job.</param>
public sealed record StageBacklogResponse(string Stage, int Waiting, int Running, int BackingOff)
{
  /// <summary>Maps a stage's queue.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="queue"/> is null.</exception>
  public static StageBacklogResponse From(StageBacklog queue)
  {
    ArgumentNullException.ThrowIfNull(queue);
    return new StageBacklogResponse(HealthNames.Of(queue.Stage), queue.Waiting, queue.Running, queue.BackingOff);
  }
}