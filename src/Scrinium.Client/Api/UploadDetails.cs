namespace Scrinium.Client.Api;

/// <summary>One upload with its timeline, as <c>GET /api/uploads/{jobId}</c> returns it (UI-20).</summary>
public sealed record UploadDetails(UploadEntry Upload, IReadOnlyList<UploadEvent> Events);