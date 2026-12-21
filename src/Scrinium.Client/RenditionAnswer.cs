namespace Scrinium.Client;

/// <summary>
/// One answer to a rendition request: its bytes, or (when <see cref="Bytes"/> is <c>null</c>) how
/// long the server asked the client to wait while it renders the rendition.
/// </summary>
internal sealed record RenditionAnswer(byte[]? Bytes, TimeSpan RetryAfter);