using Scrinium.Core.Models;

namespace Scrinium.Core.Health;

/// <summary>The jobs at one processing stage (ADMIN-1).</summary>
/// <param name="Stage">The stage.</param>
/// <param name="Waiting">Due and not held by a processing worker.</param>
/// <param name="Running">Held by a processing worker with a live lease.</param>
/// <param name="BackingOff">Not due yet: waiting for a retry or for another job.</param>
public sealed record StageBacklog(IngestionStage Stage, int Waiting, int Running, int BackingOff);