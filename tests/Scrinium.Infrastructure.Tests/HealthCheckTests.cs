using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Moq;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Infrastructure.Health.Checks;

namespace Scrinium.Infrastructure.Tests;

// ADMIN-1: each dependency check against a fake answer; no network.
public sealed class HealthCheckTests
{
  private static readonly Uri Node = new("http://dependency.test/");

  [Theory]
  [InlineData("green", HealthStatus.Healthy)]
  [InlineData("yellow", HealthStatus.Degraded)]
  [InlineData("red", HealthStatus.Unhealthy)]
  public async Task OpenSearchCheck_ClusterColour_GivesItsStatus(string colour, HealthStatus expected)
  {
    JsonObject health = new() { ["cluster_name"] = "c", ["status"] = colour, ["number_of_nodes"] = 1, ["unassigned_shards"] = 2 };
    RecordingHttpMessageHandler handler = new(health.ToJsonString());

    HealthCheckResult result = await new OpenSearchCheck(Client(handler)).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    Assert.Equal(expected, result.Status);
    Assert.Equal("Cluster is " + colour + " with 1 node; 2 shards unassigned.", result.Description);
    Assert.Equal(1L, result.Data["nodes"]);
    Assert.Equal(2L, result.Data["unassignedShards"]);
    Assert.Equal("http://dependency.test/_cluster/health", handler.Requests.Single().Uri.ToString());
  }

  [Fact]
  public async Task OpenSearchCheck_ErrorStatus_IsUnhealthy()
  {
    RecordingHttpMessageHandler handler = new("{}", HttpStatusCode.ServiceUnavailable);

    HealthCheckResult result = await new OpenSearchCheck(Client(handler)).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    Assert.Equal((HealthStatus.Unhealthy, "Answered 503 Service Unavailable."), (result.Status, result.Description));
  }

  [Fact]
  public async Task OpenSearchCheck_NoAnswer_Throws()
  {
    await Assert.ThrowsAsync<HttpRequestException>(() => new OpenSearchCheck(Client(new ThrowingHttpMessageHandler())).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task TikaCheck_Answers_IsHealthyWithItsVersion()
  {
    RecordingHttpMessageHandler handler = new("Apache Tika 3.2.3\n");

    HealthCheckResult result = await new TikaCheck(Client(handler)).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    Assert.Equal((HealthStatus.Healthy, "Apache Tika 3.2.3."), (result.Status, result.Description));
    Assert.Equal("http://dependency.test/version", handler.Requests.Single().Uri.ToString());
  }

  [Fact]
  public async Task TikaCheck_ErrorStatus_IsUnhealthy()
  {
    HealthCheckResult result = await new TikaCheck(Client(new RecordingHttpMessageHandler("", HttpStatusCode.InternalServerError))).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    Assert.Equal(HealthStatus.Unhealthy, result.Status);
  }

  [Fact]
  public async Task TikaCheck_NoAnswer_Throws()
  {
    await Assert.ThrowsAsync<HttpRequestException>(() => new TikaCheck(Client(new ThrowingHttpMessageHandler())).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GotenbergCheck_Up_IsHealthy()
  {
    RecordingHttpMessageHandler handler = new("""{"status":"up","details":{"chromium":{"status":"up"}}}""");

    HealthCheckResult result = await new GotenbergCheck(Client(handler)).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    Assert.Equal(HealthStatus.Healthy, result.Status);
    Assert.Equal("http://dependency.test/health", handler.Requests.Single().Uri.ToString());
  }

  [Fact]
  public async Task GotenbergCheck_Down_IsUnhealthy()
  {
    RecordingHttpMessageHandler handler = new("""{"status":"down"}""", HttpStatusCode.ServiceUnavailable);

    HealthCheckResult result = await new GotenbergCheck(Client(handler)).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    Assert.Equal((HealthStatus.Unhealthy, "Reports itself down."), (result.Status, result.Description));
  }

  [Fact]
  public async Task GotenbergCheck_ErrorWithoutJson_IsUnhealthy()
  {
    RecordingHttpMessageHandler handler = new("Bad gateway", HttpStatusCode.BadGateway);

    HealthCheckResult result = await new GotenbergCheck(Client(handler)).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    Assert.Equal((HealthStatus.Unhealthy, "Answered 502 Bad Gateway."), (result.Status, result.Description));
  }

  [Fact]
  public async Task GotenbergCheck_NoAnswer_Throws()
  {
    await Assert.ThrowsAsync<HttpRequestException>(() => new GotenbergCheck(Client(new ThrowingHttpMessageHandler())).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task IdentityProviderCheck_DiscoveryAndKeysAnswer_IsHealthy()
  {
    RecordingHttpMessageHandler handler = new();
    handler.ResponseBodies.Enqueue("""{"issuer":"http://idp.test/realms/scrinium","jwks_uri":"http://idp.test/realms/scrinium/certs"}""");
    handler.ResponseBodies.Enqueue("""{"keys":[{"kid":"a"},{"kid":"b"}]}""");

    HealthCheckResult result = await new IdentityProviderCheck(new HttpClient(handler), "http://idp.test/realms/scrinium").CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    Assert.Equal(HealthStatus.Healthy, result.Status);
    Assert.Equal(2, result.Data["keys"]);
    Assert.Equal(
      ["http://idp.test/realms/scrinium/.well-known/openid-configuration", "http://idp.test/realms/scrinium/certs"],
      handler.Requests.Select(r => r.Uri.ToString()));
  }

  [Fact]
  public async Task IdentityProviderCheck_NoKeys_IsUnhealthy()
  {
    RecordingHttpMessageHandler handler = new();
    handler.ResponseBodies.Enqueue("""{"jwks_uri":"http://idp.test/certs"}""");
    handler.ResponseBodies.Enqueue("""{"keys":[]}""");

    HealthCheckResult result = await new IdentityProviderCheck(new HttpClient(handler), "http://idp.test/").CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    Assert.Equal((HealthStatus.Unhealthy, "The provider publishes no signing keys."), (result.Status, result.Description));
  }

  [Fact]
  public async Task IdentityProviderCheck_DiscoveryErrorStatus_IsUnhealthy()
  {
    RecordingHttpMessageHandler handler = new("{}", HttpStatusCode.NotFound);

    HealthCheckResult result = await new IdentityProviderCheck(new HttpClient(handler), "http://idp.test/realms/x").CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    Assert.Equal((HealthStatus.Unhealthy, "The discovery document answered 404 Not Found."), (result.Status, result.Description));
  }

  [Fact]
  public async Task IdentityProviderCheck_NoAnswer_Throws()
  {
    IdentityProviderCheck check = new(new HttpClient(new ThrowingHttpMessageHandler()), "http://idp.test/realms/x");

    await Assert.ThrowsAsync<HttpRequestException>(() => check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken));
  }

  [Fact]
  public void IdentityProviderCheck_RelativeIssuer_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => new IdentityProviderCheck(new HttpClient(), "realms/x"));
  }

  [Fact]
  public async Task BlobStorageCheck_NoBlobUnderTheProbeKey_IsHealthy()
  {
    Mock<IStorageService> storage = new(MockBehavior.Strict);
    storage.Setup(s => s.OpenBlobAsync(BlobStorageCheck.ProbeKey, It.IsAny<CancellationToken>())).ReturnsAsync((StoredBlob?)null);

    HealthCheckResult result = await new BlobStorageCheck(storage.Object).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    Assert.Equal(HealthStatus.Healthy, result.Status);
  }

  [Fact]
  public async Task BlobStorageCheck_BlobUnderTheProbeKey_IsHealthyAndDisposesIt()
  {
    MemoryStream content = new([1]);
    Mock<IStorageService> storage = new();
    storage.Setup(s => s.OpenBlobAsync(BlobStorageCheck.ProbeKey, It.IsAny<CancellationToken>())).ReturnsAsync(new StoredBlob(content, null, 1));

    HealthCheckResult result = await new BlobStorageCheck(storage.Object).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    Assert.Equal(HealthStatus.Healthy, result.Status);
    Assert.False(content.CanRead);
  }

  [Fact]
  public async Task BlobStorageCheck_StoreFails_Throws()
  {
    Mock<IStorageService> storage = new();
    storage.Setup(s => s.OpenBlobAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("refused"));

    await Assert.ThrowsAsync<HttpRequestException>(() => new BlobStorageCheck(storage.Object).CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken));
  }

  private static HttpClient Client(HttpMessageHandler handler) => new(handler) { BaseAddress = Node };
}