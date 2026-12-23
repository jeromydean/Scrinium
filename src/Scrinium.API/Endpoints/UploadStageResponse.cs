namespace Scrinium.API.Endpoints;

/// <summary>One stage chip of an upload (API-2).</summary>
/// <param name="Name">The chip's name, e.g. <c>Split</c> or <c>OCR</c>.</param>
/// <param name="State"><c>pending</c>, <c>active</c>, <c>done</c>, <c>failed</c> or <c>skipped</c>.</param>
public sealed record UploadStageResponse(string Name, string State);