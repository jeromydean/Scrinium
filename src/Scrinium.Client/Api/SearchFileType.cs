namespace Scrinium.Client.Api;

/// <summary>A file type a search can be filtered by (<c>contentType</c>).</summary>
/// <param name="Label">The name people see, e.g. "PDF".</param>
/// <param name="ContentType">The content type sent to the API, e.g. <c>application/pdf</c>.</param>
public sealed record SearchFileType(string Label, string ContentType);