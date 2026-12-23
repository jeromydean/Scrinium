namespace Scrinium.API.Network;

/// <summary>The <c>Network</c> section: how the API sees callers' addresses (AUDIT-0).</summary>
public sealed class NetworkOptions
{
  /// <summary>The configuration section.</summary>
  public const string SectionName = "Network";

  /// <summary>
  /// The IP addresses of the reverse proxies whose <c>X-Forwarded-For</c> is believed. Empty (the default and
  /// dev): the header is ignored and the connection's address is the caller's.
  /// </summary>
  public List<string> KnownProxies { get; } = [];
}