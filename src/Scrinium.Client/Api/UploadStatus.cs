namespace Scrinium.Client.Api;

/// <summary>An accepted upload's progress, as <c>GET /api/documents/uploads/{jobId}</c> returns it.</summary>
/// <param name="State">Where the server is with it.</param>
/// <param name="Error">For <see cref="UploadProcessingState.Failed"/>, a sentence that can be shown to the user; otherwise <c>null</c>.</param>
public sealed record UploadStatus(UploadProcessingState State, string? Error);