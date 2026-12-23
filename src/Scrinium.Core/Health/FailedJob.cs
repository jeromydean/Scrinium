using Scrinium.Core.Models;

namespace Scrinium.Core.Health;

/// <summary>A failed upload as the failures list counts it (ADMIN-1); no file name.</summary>
/// <param name="Stage">The stage it failed at.</param>
/// <param name="Error">Its last error.</param>
/// <param name="FailedAt">When it failed (UTC).</param>
public sealed record FailedJob(IngestionStage Stage, string? Error, DateTime FailedAt);