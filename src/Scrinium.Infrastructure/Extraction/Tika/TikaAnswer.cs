using System.Net;

namespace Scrinium.Infrastructure.Extraction.Tika;

/// <summary>Tika's status and body for one request.</summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="Body">The whole body.</param>
internal sealed record TikaAnswer(HttpStatusCode Status, string Body)
{
  /// <summary>The body, cut to <see cref="TikaRequest.MaxLoggedBodyLength"/> characters for a log line.</summary>
  public string BodyForLog => Body.Length <= TikaRequest.MaxLoggedBodyLength ? Body : Body[..TikaRequest.MaxLoggedBodyLength];
}