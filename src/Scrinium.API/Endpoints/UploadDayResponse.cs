using Scrinium.Core.Health;

namespace Scrinium.API.Endpoints;

/// <summary>One day of <see cref="UploadStatsResponse"/>.</summary>
/// <param name="Day">The day.</param>
/// <param name="Uploads">Uploads received that day.</param>
/// <param name="Done">Of those, processed to the end.</param>
/// <param name="Failed">Of those, failed.</param>
/// <param name="Running">Of those, still being processed.</param>
public sealed record UploadDayResponse(DateOnly Day, int Uploads, int Done, int Failed, int Running)
{
  /// <summary>Maps a day.</summary>
  public static UploadDayResponse From(UploadDay day)
  {
    ArgumentNullException.ThrowIfNull(day);
    return new UploadDayResponse(day.Day, day.Uploads, day.Done, day.Failed, day.Running);
  }
}