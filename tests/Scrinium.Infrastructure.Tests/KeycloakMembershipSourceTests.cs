using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Security;
using Scrinium.Infrastructure.Keycloak;

namespace Scrinium.Infrastructure.Tests;

public sealed class KeycloakMembershipSourceTests
{
  private const string UserId = "c3756dd4-0000-4000-8000-0000000000e1";
  private const string TokenAnswer = """{"access_token":"service-token","expires_in":300}""";

  private static readonly KeycloakRealm Realm = new("http://keycloak.test/realms/scrinium", "scrinium-membership", "dev-secret");

  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));

  [Fact]
  public async Task GetGroupsAsync_OnePage_SignsInWithClientCredentialsAndReturnsTheGroupIdsAndNames()
  {
    RecordingHttpMessageHandler handler = Handler(TokenAnswer, Groups(("g1", "engineering"), ("g2", "finance")));

    IReadOnlyList<ExternalGroup> groups = await Source(handler).GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken);

    Assert.Equal([new ExternalGroup("g1", "engineering"), new ExternalGroup("g2", "finance")], groups);
    Assert.Collection(
      handler.Requests,
      token =>
      {
        Assert.Equal((HttpMethod.Post, "http://keycloak.test/realms/scrinium/protocol/openid-connect/token"), (token.Method, token.Uri.AbsoluteUri));
        Assert.Equal("grant_type=client_credentials&client_id=scrinium-membership&client_secret=dev-secret", token.Body);
      },
      page => Assert.Equal((HttpMethod.Get, "http://keycloak.test/admin/realms/scrinium/users/" + UserId + "/groups?briefRepresentation=true&first=0&max=100"), (page.Method, page.Uri.AbsoluteUri)));
  }

  [Fact]
  public async Task GetGroupsAsync_FullPage_ReadsTheNextPage()
  {
    (string, string?)[] fullPage = Enumerable.Range(0, KeycloakMembershipSource.PageSize).Select(i => ("g" + i, (string?)null)).ToArray();
    RecordingHttpMessageHandler handler = Handler(TokenAnswer, Groups(fullPage), Groups(("last", null)));

    IReadOnlyList<ExternalGroup> groups = await Source(handler).GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken);

    Assert.Equal(KeycloakMembershipSource.PageSize + 1, groups.Count);
    Assert.EndsWith("first=100&max=100", handler.Requests[2].Uri.AbsoluteUri);
  }

  [Fact]
  public async Task GetGroupsAsync_GroupWithoutId_IsLeftOut()
  {
    RecordingHttpMessageHandler handler = Handler(TokenAnswer, """[{"name":"no-id"},{"id":" ","name":"blank"},{"id":"g1"}]""");

    IReadOnlyList<ExternalGroup> groups = await Source(handler).GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken);

    Assert.Equal([new ExternalGroup("g1", null)], groups);
  }

  [Fact]
  public async Task GetGroupsAsync_AskedAgainWithinAMinute_UsesTheCachedGroups()
  {
    RecordingHttpMessageHandler handler = Handler(TokenAnswer, Groups(("g1", null)));
    KeycloakMembershipSource source = Source(handler);
    await source.GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken);

    _time.Advance(TimeSpan.FromSeconds(59));
    IReadOnlyList<ExternalGroup> groups = await source.GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken);

    Assert.Equal([new ExternalGroup("g1", null)], groups);
    Assert.Equal(2, handler.Requests.Count);
  }

  [Fact]
  public async Task GetGroupsAsync_AskedAgainAfterAMinute_ReadsAgainWithTheCachedToken()
  {
    RecordingHttpMessageHandler handler = Handler(TokenAnswer, Groups(("g1", null)), Groups(("g2", null)));
    KeycloakMembershipSource source = Source(handler);
    await source.GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken);

    _time.Advance(TimeSpan.FromSeconds(61));
    IReadOnlyList<ExternalGroup> groups = await source.GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken);

    Assert.Equal([new ExternalGroup("g2", null)], groups);
    Assert.Equal([HttpMethod.Post, HttpMethod.Get, HttpMethod.Get], handler.Requests.Select(r => r.Method));
  }

  [Fact]
  public async Task GetGroupsAsync_TokenRefusedOnce_SignsInAgainAndRetries()
  {
    RecordingHttpMessageHandler handler = Handler(TokenAnswer, "{}", TokenAnswer, Groups(("g1", null)));
    handler.ResponseStatuses.Enqueue(HttpStatusCode.OK);
    handler.ResponseStatuses.Enqueue(HttpStatusCode.Unauthorized);

    IReadOnlyList<ExternalGroup> groups = await Source(handler).GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken);

    Assert.Equal([new ExternalGroup("g1", null)], groups);
    Assert.Equal([HttpMethod.Post, HttpMethod.Get, HttpMethod.Post, HttpMethod.Get], handler.Requests.Select(r => r.Method));
  }

  [Fact]
  public async Task GetGroupsAsync_TokenRefusedTwice_ThrowsMembershipUnavailable()
  {
    RecordingHttpMessageHandler handler = Handler(TokenAnswer, "{}", TokenAnswer, "{}");
    foreach (HttpStatusCode status in new[] { HttpStatusCode.OK, HttpStatusCode.Unauthorized, HttpStatusCode.OK, HttpStatusCode.Unauthorized })
    {
      handler.ResponseStatuses.Enqueue(status);
    }

    await Assert.ThrowsAsync<MembershipUnavailableException>(() => Source(handler).GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetGroupsAsync_UnknownUser_HasNoGroups()
  {
    RecordingHttpMessageHandler handler = Handler(TokenAnswer, "{}");
    handler.ResponseStatuses.Enqueue(HttpStatusCode.OK);
    handler.ResponseStatuses.Enqueue(HttpStatusCode.NotFound);

    Assert.Empty(await Source(handler).GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData(HttpStatusCode.InternalServerError)]
  [InlineData(HttpStatusCode.Forbidden)]
  public async Task GetGroupsAsync_GroupsRequestFails_ThrowsMembershipUnavailableAndCachesNothing(HttpStatusCode status)
  {
    RecordingHttpMessageHandler handler = Handler(TokenAnswer, "{}", Groups(("g1", null)));
    handler.ResponseStatuses.Enqueue(HttpStatusCode.OK);
    handler.ResponseStatuses.Enqueue(status);
    KeycloakMembershipSource source = Source(handler);

    await Assert.ThrowsAsync<MembershipUnavailableException>(() => source.GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken));

    Assert.Equal([new ExternalGroup("g1", null)], await source.GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetGroupsAsync_SignInRefused_ThrowsMembershipUnavailable()
  {
    RecordingHttpMessageHandler handler = new("""{"error":"unauthorized_client"}""", HttpStatusCode.Unauthorized);

    await Assert.ThrowsAsync<MembershipUnavailableException>(() => Source(handler).GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken));
  }

  [Theory]
  [InlineData("""{"expires_in":300}""")]
  [InlineData("not json")]
  public async Task GetGroupsAsync_UnusableTokenAnswer_ThrowsMembershipUnavailable(string answer)
  {
    RecordingHttpMessageHandler handler = Handler(answer);

    await Assert.ThrowsAsync<MembershipUnavailableException>(() => Source(handler).GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetGroupsAsync_GroupsAnswerNotJson_ThrowsMembershipUnavailable()
  {
    RecordingHttpMessageHandler handler = Handler(TokenAnswer, "<html>");

    await Assert.ThrowsAsync<MembershipUnavailableException>(() => Source(handler).GetGroupsAsync(Realm, UserId, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetGroupsAsync_BlankUserId_ThrowsArgumentException()
  {
    await Assert.ThrowsAsync<ArgumentException>(() => Source(Handler()).GetGroupsAsync(Realm, " ", TestContext.Current.CancellationToken));
  }

  private KeycloakMembershipSource Source(RecordingHttpMessageHandler handler) =>
    new(new HttpClient(handler), new KeycloakMembershipCache(_time), NullLogger<KeycloakMembershipSource>.Instance);

  private static RecordingHttpMessageHandler Handler(params string[] bodies)
  {
    RecordingHttpMessageHandler handler = new("[]");
    foreach (string body in bodies)
    {
      handler.ResponseBodies.Enqueue(body);
    }

    return handler;
  }

  private static string Groups(params (string Id, string? Name)[] groups) =>
    JsonSerializer.Serialize(groups.Select(g => new Dictionary<string, string?> { ["id"] = g.Id, ["name"] = g.Name }));
}