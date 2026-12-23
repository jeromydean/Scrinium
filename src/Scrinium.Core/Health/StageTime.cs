using Scrinium.Core.Models;

namespace Scrinium.Core.Health;

/// <summary>
/// How long one processing stage took (ADMIN-1): from the job's previous event to the stage's
/// <see cref="IngestionJobEventKind.StageFinished"/>, so a retried stage counts its last attempt.
/// </summary>
/// <param name="Stage">The stage.</param>
/// <param name="MedianSeconds">The median, in seconds.</param>
/// <param name="P95Seconds">The 95th percentile, in seconds.</param>
/// <param name="Count">How many times the stage finished in the period.</param>
public sealed record StageTime(IngestionStage Stage, double MedianSeconds, double P95Seconds, int Count);