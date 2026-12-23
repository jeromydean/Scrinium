namespace Scrinium.Core.Health;

/// <summary>The uploads of one day in the admin's time zone (ADMIN-1, the System status page's bar chart).</summary>
/// <param name="Day">The day.</param>
/// <param name="Uploads">Uploads received that day.</param>
/// <param name="Done">Of those, the ones processed to the end.</param>
/// <param name="Failed">Of those, the ones that failed.</param>
/// <param name="Running">Of those, the ones still being processed.</param>
public sealed record UploadDay(DateOnly Day, int Uploads, int Done, int Failed, int Running);