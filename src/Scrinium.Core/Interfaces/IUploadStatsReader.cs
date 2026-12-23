using Scrinium.Core.Health;

namespace Scrinium.Core.Interfaces;

/// <summary>Reads the System status page's charts by day from the jobs and their events (ADMIN-1).</summary>
public interface IUploadStatsReader
{
  /// <summary>The uploads received on each day of <paramref name="period"/>, oldest first, a row for every day.</summary>
  Task<IReadOnlyList<UploadDay>> GetUploadsPerDayAsync(StatsPeriod period, CancellationToken ct = default);

  /// <summary>How long each stage took when it finished in <paramref name="period"/>, in stage order; stages that never finished are left out.</summary>
  Task<IReadOnlyList<StageTime>> GetStageTimesAsync(StatsPeriod period, CancellationToken ct = default);
}