namespace Scrinium.Client.Api;

/// <summary>One stage chip of an upload (UI-20).</summary>
/// <param name="Name">Received, Convert, Split, Text, OCR, Attach or Indexed.</param>
/// <param name="State">"pending", "active", "done", "failed" or "skipped".</param>
public sealed record UploadStage(string Name, string State);