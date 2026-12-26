namespace Scrinium.DocumentGenerator.Samples;

/// <summary>An accepted upload whose date isn't written yet, kept in <see cref="SeedProgress"/>.</summary>
/// <param name="Number">The document's number in the set.</param>
/// <param name="JobId">The upload's job.</param>
/// <param name="UploadedAt">The upload time it is to get, in UTC.</param>
public sealed record PendingUploadDate(int Number, Guid JobId, DateTimeOffset UploadedAt);