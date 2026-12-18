using System.Net.Http.Headers;

namespace Scrinium.Client.Tests;

/// <summary>One part of a multipart request recorded by <see cref="RecordingHttpMessageHandler"/>.</summary>
/// <param name="Headers">The part's own content headers (disposition and type).</param>
/// <param name="Body">The part's body as text.</param>
public sealed record RecordedPart(HttpContentHeaders Headers, string Body);