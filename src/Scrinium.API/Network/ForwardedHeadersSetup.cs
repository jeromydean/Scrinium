using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Scrinium.API.Network;

/// <summary>
/// Believes <c>X-Forwarded-For</c> only from the configured proxies (AUDIT-0). ASP.NET's defaults trust
/// loopback, which would let anything on the API's host claim any address; and with both of its trust lists
/// empty it trusts every proxy, so with no proxy configured the header isn't read at all.
/// </summary>
public static class ForwardedHeadersSetup
{
  /// <summary>
  /// Sets <paramref name="forwarded"/> to read only <c>X-Forwarded-For</c>, and only from <paramref name="network"/>'s
  /// proxies; with none, to read no forwarded header.
  /// </summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  /// <exception cref="ArgumentException">A proxy is not an IP address.</exception>
  public static void Apply(ForwardedHeadersOptions forwarded, NetworkOptions network)
  {
    ArgumentNullException.ThrowIfNull(forwarded);
    ArgumentNullException.ThrowIfNull(network);
    forwarded.KnownProxies.Clear();
    forwarded.KnownIPNetworks.Clear();
    forwarded.ForwardedHeaders = network.KnownProxies.Count == 0 ? ForwardedHeaders.None : ForwardedHeaders.XForwardedFor;
    foreach (string proxy in network.KnownProxies)
    {
      if (!IPAddress.TryParse(proxy?.Trim(), out IPAddress? address))
      {
        throw new ArgumentException($"{NetworkOptions.SectionName}:KnownProxies has '{proxy}', which is not an IP address.", nameof(network));
      }

      forwarded.KnownProxies.Add(address);
    }
  }
}