namespace Scrinium.Client.Api;

/// <summary>Pages done of the current stage (OCR, UI-20).</summary>
/// <param name="Done">Pages done.</param>
/// <param name="Total">Pages in all.</param>
public sealed record UploadProgress(int Done, int Total);