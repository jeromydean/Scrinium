using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Scrinium.Core.Audit;
using Scrinium.Core.Constants;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

// AUDIT-0: the address an event records is the connection's, unless the connection is a configured proxy;
// only then is X-Forwarded-For believed. The test server has no real connection, so a startup filter gives
// every request the address of a would-be proxy before the API's pipeline runs.
public sealed class ForwardedHeadersTests : IClassFixture<ScriniumApiFactory>
{
  private const string ProxyAddress = "10.0.0.5";
  private const string ClaimedAddress = "203.0.113.9";

  private readonly ScriniumApiFactory _factory;

  public ForwardedHeadersTests(ScriniumApiFactory factory)
  {
    _factory = factory;
  }

  [Fact]
  public async Task Upload_ForwardedForFromAnUntrustedConnection_RecordsTheConnectionsAddress()
  {
    using WebApplicationFactory<Program> api = WithConnectionFrom(ProxyAddress, knownProxy: null);

    (Guid principalId, OutboxMessage message) = await UploadAsync(api, ClaimedAddress);

    Assert.Equal(
      (Identity.FromGuid(principalId), ActorKind.User, TestTokens.DevClientId, ProxyAddress),
      (message.ActorPrincipalId, message.ActorKind, message.ClientId, message.IpAddress));
  }

  [Fact]
  public async Task Upload_ForwardedForFromAConfiguredProxy_RecordsTheForwardedAddress()
  {
    using WebApplicationFactory<Program> api = WithConnectionFrom(ProxyAddress, knownProxy: ProxyAddress);

    (_, OutboxMessage message) = await UploadAsync(api, ClaimedAddress);

    Assert.Equal(ClaimedAddress, message.IpAddress);
  }

  [Fact]
  public async Task Upload_LoopbackConnectionNotConfigured_IsNotTrusted()
  {
    // ASP.NET trusts loopback proxies by default; the API clears that.
    using WebApplicationFactory<Program> api = WithConnectionFrom("127.0.0.1", knownProxy: null);

    (_, OutboxMessage message) = await UploadAsync(api, ClaimedAddress);

    Assert.Equal("127.0.0.1", message.IpAddress);
  }

  [Fact]
  public async Task Upload_Service_RecordsAServiceActorWithItsClient()
  {
    using WebApplicationFactory<Program> api = WithConnectionFrom(ProxyAddress, knownProxy: null);
    string token = TestTokens.Create(_factory.SigningKey, TestTokens.ServiceClaims(ScriniumApiFactory.ServiceClientId));

    OutboxMessage message = await UploadWithAsync(api, token, forwardedFor: null);

    Assert.Equal((ActorKind.Service, ScriniumApiFactory.ServiceClientId, ProxyAddress), (message.ActorKind, message.ClientId, message.IpAddress));
  }

  private WebApplicationFactory<Program> WithConnectionFrom(string address, string? knownProxy) =>
    _factory.WithWebHostBuilder(builder =>
    {
      builder.ConfigureServices(services => services.AddTransient<IStartupFilter>(_ => new RemoteAddressStartupFilter(IPAddress.Parse(address))));
      if (knownProxy is not null)
      {
        builder.UseSetting("Network:KnownProxies:0", knownProxy);
      }
    });

  private async Task<(Guid PrincipalId, OutboxMessage Message)> UploadAsync(WebApplicationFactory<Program> api, string forwardedFor)
  {
    string subject = Guid.NewGuid().ToString();
    string token = TestTokens.Create(_factory.SigningKey, TestTokens.UserClaims(subject, "uploader", [TestTokens.ContributorsGroupId]));
    OutboxMessage message = await UploadWithAsync(api, token, forwardedFor);
    using (ScriniumDbContext db = _factory.CreateDbContext())
    {
      Principal principal = await db.Principals.SingleAsync(p => p.Kind == PrincipalKind.User && p.ExternalId == subject, TestContext.Current.CancellationToken);
      return (principal.Id.Value, message);
    }
  }

  // Uploads into a new bundle (DocumentIngestionService writes its BundleIndexed event) and returns that event.
  private async Task<OutboxMessage> UploadWithAsync(WebApplicationFactory<Program> api, string token, string? forwardedFor)
  {
    using (MultipartFormDataContent form = new())
    {
      ByteArrayContent file = new(Encoding.ASCII.GetBytes("%PDF-1.4 synthetic forwarded test " + Guid.NewGuid()));
      file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
      form.Add(file, "file", "forwarded.pdf");
      using (HttpRequestMessage request = new(HttpMethod.Post, "/api/documents/upload") { Content = form })
      {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (forwardedFor is not null)
        {
          request.Headers.Add("X-Forwarded-For", forwardedFor);
        }

        HttpResponseMessage response = await api.CreateClient().SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Guid bundleId;
        using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
        {
          bundleId = body.RootElement.GetProperty("bundleId").GetGuid();
        }

        string payload = OutboxPayload.ForEntity(Identity.FromGuid(bundleId));
        using (ScriniumDbContext db = _factory.CreateDbContext())
        {
          return await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Type == OutboxMessageTypes.BundleIndexed && m.Payload == payload, TestContext.Current.CancellationToken);
        }
      }
    }
  }

  // Sets the connection's address ahead of the API's own middleware (startup filters wrap the pipeline).
  private sealed class RemoteAddressStartupFilter : IStartupFilter
  {
    private readonly IPAddress _address;

    public RemoteAddressStartupFilter(IPAddress address)
    {
      _address = address;
    }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
      app.Use((context, nextMiddleware) =>
      {
        context.Connection.RemoteIpAddress = _address;
        return nextMiddleware(context);
      });
      next(app);
    };
  }
}