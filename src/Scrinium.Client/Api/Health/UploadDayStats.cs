namespace Scrinium.Client.Api.Health;

/// <summary>One day's uploads (ADMIN-1).</summary>
/// <param name="Day">The day.</param>
/// <param name="Uploads">Uploads received.</param>
/// <param name="Done">Of those, processed to the end.</param>
/// <param name="Failed">Of those, failed.</param>
/// <param name="Running">Of those, still being processed.</param>
public sealed record UploadDayStats(
  DateOnly Day,
  int Uploads,
  int Done,
  int Failed,
  int Running);