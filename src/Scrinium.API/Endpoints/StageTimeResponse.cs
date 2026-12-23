using Scrinium.Core.Health;

namespace Scrinium.API.Endpoints;

/// <summary>One stage of <see cref="StageTimesResponse"/>.</summary>
/// <param name="Stage">The stage, e.g. <c>convert</c>.</param>
/// <param name="MedianSeconds">The median time, in seconds.</param>
/// <param name="P95Seconds">The 95th percentile, in seconds.</param>
/// <param name="Count">How many times the stage finished.</param>
public sealed record StageTimeResponse(string Stage, double MedianSeconds, double P95Seconds, int Count)
{
  /// <summary>Maps a stage's time.</summary>
  public static StageTimeResponse From(StageTime time)
  {
    ArgumentNullException.ThrowIfNull(time);
    return new StageTimeResponse(HealthNames.Of(time.Stage), time.MedianSeconds, time.P95Seconds, time.Count);
  }
}