namespace Scrinium.API.Endpoints;

/// <summary>How far the current stage has got, e.g. pages read by OCR.</summary>
/// <param name="Done">Items done.</param>
/// <param name="Total">Items in all.</param>
public sealed record UploadProgressResponse(int Done, int Total);