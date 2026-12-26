namespace Scrinium.DocumentGenerator.Samples;

/// <summary>An upload whose date is to be written.</summary>
/// <param name="JobId">The upload's job.</param>
/// <param name="UploadedAt">The new upload time, in UTC.</param>
public sealed record UploadDateChange(Guid JobId, DateTimeOffset UploadedAt);