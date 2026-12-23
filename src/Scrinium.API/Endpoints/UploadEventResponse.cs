namespace Scrinium.API.Endpoints;

/// <summary>One step of an upload's timeline.</summary>
/// <param name="At">When it happened.</param>
/// <param name="Kind"><c>received</c>, <c>stage_finished</c>, <c>retry_scheduled</c>, <c>failed</c>, <c>restarted</c> or <c>lease_lost</c>.</param>
/// <param name="Stage">The stage chip it concerns, or <c>null</c>.</param>
/// <param name="Detail">A short note, or <c>null</c>.</param>
public sealed record UploadEventResponse(DateTimeOffset At, string Kind, string? Stage, string? Detail);