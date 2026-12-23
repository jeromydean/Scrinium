using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Scrinium.API.Network;

namespace Scrinium.API.Tests;

public sealed class ForwardedHeadersSetupTests
{
  [Fact]
  public void Apply_NoProxies_ReadsNoForwardedHeaderAndTrustsNobody()
  {
    ForwardedHeadersOptions forwarded = new();

    ForwardedHeadersSetup.Apply(forwarded, new NetworkOptions());

    Assert.Equal(ForwardedHeaders.None, forwarded.ForwardedHeaders);
    Assert.Empty(forwarded.KnownProxies);
    Assert.Empty(forwarded.KnownIPNetworks);
  }

  [Fact]
  public void Apply_Proxies_ReadsForwardedForFromThemOnly()
  {
    ForwardedHeadersOptions forwarded = new();
    NetworkOptions network = new();
    network.KnownProxies.Add("10.0.0.5");
    network.KnownProxies.Add(" 2001:db8::5 ");

    ForwardedHeadersSetup.Apply(forwarded, network);

    Assert.Equal(ForwardedHeaders.XForwardedFor, forwarded.ForwardedHeaders);
    Assert.Equal([IPAddress.Parse("10.0.0.5"), IPAddress.Parse("2001:db8::5")], forwarded.KnownProxies);
    Assert.Empty(forwarded.KnownIPNetworks);
  }

  [Theory]
  [InlineData("proxy.example.test")]
  [InlineData("")]
  public void Apply_ProxyThatIsNotAnAddress_ThrowsArgumentException(string proxy)
  {
    NetworkOptions network = new();
    network.KnownProxies.Add(proxy);

    Assert.Throws<ArgumentException>(() => ForwardedHeadersSetup.Apply(new ForwardedHeadersOptions(), network));
  }

  [Fact]
  public void Apply_NullArgument_ThrowsArgumentNullException()
  {
    // null! tests the guards.
    Assert.Throws<ArgumentNullException>(() => ForwardedHeadersSetup.Apply(null!, new NetworkOptions()));
    Assert.Throws<ArgumentNullException>(() => ForwardedHeadersSetup.Apply(new ForwardedHeadersOptions(), null!));
  }
}