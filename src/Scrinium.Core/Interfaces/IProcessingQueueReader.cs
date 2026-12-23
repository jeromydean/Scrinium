using Scrinium.Core.Health;

namespace Scrinium.Core.Interfaces;

/// <summary>Reads the processing queue for admins (ADMIN-1). Never returns file names.</summary>
public interface IProcessingQueueReader
{
  /// <summary>The queue at <paramref name="now"/> (UTC), with stuck jobs decided by <paramref name="thresholds"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="thresholds"/> is null.</exception>
  Task<ProcessingBacklog> GetAsync(DateTime now, HealthThresholds thresholds, CancellationToken ct = default);
}