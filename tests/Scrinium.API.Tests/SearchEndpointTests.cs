using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Moq;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Tests;

public sealed class SearchEndpointTests : IClassFixture<ScriniumApiFactory>
{
  private const string SearchPath = "/api/search";

  private static readonly string[] DevUserTokens =
  [
    "dept_engineering",
    "role_document:read",
    "role_document:write",
    "role_user",
    "user_" + TestTokens.DevUserSubject,
  ];

  private readonly ScriniumApiFactory _factory;

  public SearchEndpointTests(ScriniumApiFactory factory)
  {
    _factory = factory;

    // xUnit runs the tests of one class one at a time; start each with a clean mock.
    _factory.Search.Reset();
  }

  [Fact]
  public async Task Search_NoToken_Returns401()
  {
    HttpResponseMessage response = await GetAsync(SearchPath + "?q=invoice", token: null);

    Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
  }

  [Fact]
  public async Task Search_ValidTokenWithoutIdRoleOrDepartmentClaims_Returns403AndDoesNotSearch()
  {
    Dictionary<string, object> claims = new()
    {
      ["aud"] = TestTokens.Audience,
      ["preferred_username"] = "service-without-identity",
    };
    string token = TestTokens.Create(_factory.SigningKey, claims);

    HttpResponseMessage response = await GetAsync(SearchPath + "?q=invoice", token);

    Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    VerifyNotSearched();
  }

  [Fact]
  public async Task Search_DevUserToken_PassesClaimTokensQueryAndPaging()
  {
    SearchCall call = SetupSearch(SheetSearchResult.Empty);

    HttpResponseMessage response = await GetAsync(SearchPath + "?q=acme%20invoice&offset=40&limit=10", DevUserToken());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal("acme invoice", call.Query);
    Assert.Equal(DevUserTokens, call.Tokens.Order(StringComparer.Ordinal).ToArray());
    Assert.Equal(40, call.Offset);
    Assert.Equal(10, call.Limit);
  }

  [Fact]
  public async Task Search_NoParameters_SearchesBlankQueryWithOffset0Limit20()
  {
    SearchCall call = SetupSearch(SheetSearchResult.Empty);

    HttpResponseMessage response = await GetAsync(SearchPath, DevUserToken());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal(string.Empty, call.Query);
    Assert.Equal(0, call.Offset);
    Assert.Equal(20, call.Limit);
  }

  [Fact]
  public async Task Search_MaximumOffsetAndLimit_Returns200()
  {
    SearchCall call = SetupSearch(SheetSearchResult.Empty);

    HttpResponseMessage response = await GetAsync(SearchPath + "?offset=10000&limit=100", DevUserToken());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    Assert.Equal(10000, call.Offset);
    Assert.Equal(100, call.Limit);
  }

  [Fact]
  public async Task Search_Hits_ReturnsTotalDocumentNumberAndPlainGuidStrings()
  {
    Guid rootId = Guid.NewGuid();
    Guid childId = Guid.NewGuid();
    SheetSearchResult result = new(42,
    [
      new SheetSearchHit(Identity.FromGuid(rootId), Identity.FromGuid(rootId), 0, 10423),
      new SheetSearchHit(Identity.FromGuid(childId), Identity.FromGuid(rootId), 2, null),
    ]);
    SetupSearch(result);

    HttpResponseMessage response = await GetAsync(SearchPath + "?q=invoices&offset=5&limit=2", DevUserToken());

    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    using (JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)))
    {
      JsonElement root = body.RootElement;
      Assert.Equal(42, root.GetProperty("total").GetInt64());
      Assert.Equal(5, root.GetProperty("offset").GetInt32());
      Assert.Equal(2, root.GetProperty("limit").GetInt32());
      Assert.Collection(
        root.GetProperty("hits").EnumerateArray(),
        hit =>
        {
          Assert.Equal(JsonValueKind.String, hit.GetProperty("sheetId").ValueKind);
          Assert.Equal(rootId, hit.GetProperty("sheetId").GetGuid());
          Assert.Equal(rootId, hit.GetProperty("rootId").GetGuid());
          Assert.Equal(0, hit.GetProperty("sequenceNumber").GetInt32());
          Assert.Equal(10423, hit.GetProperty("documentNumber").GetInt64());
          Assert.False(hit.TryGetProperty("rootName", out _));
        },
        hit =>
        {
          Assert.Equal(JsonValueKind.String, hit.GetProperty("rootId").ValueKind);
          Assert.Equal(childId, hit.GetProperty("sheetId").GetGuid());
          Assert.Equal(rootId, hit.GetProperty("rootId").GetGuid());
          Assert.Equal(2, hit.GetProperty("sequenceNumber").GetInt32());
          Assert.Equal(JsonValueKind.Null, hit.GetProperty("documentNumber").ValueKind);
        });
    }
  }

  [Theory]
  [InlineData("offset=-1")]
  [InlineData("offset=10001")]
  [InlineData("offset=1.5")]
  [InlineData("limit=0")]
  [InlineData("limit=101")]
  [InlineData("limit=abc")]
  public async Task Search_InvalidPaging_Returns400AndDoesNotSearch(string queryString)
  {
    HttpResponseMessage response = await GetAsync(SearchPath + "?" + queryString, DevUserToken());

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    VerifyNotSearched();
  }

  [Fact]
  public async Task Search_QueryOver500Characters_Returns400AndDoesNotSearch()
  {
    string longQuery = new('a', 501);

    HttpResponseMessage response = await GetAsync(SearchPath + "?q=" + Uri.EscapeDataString(longQuery), DevUserToken());

    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    VerifyNotSearched();
  }

  private string DevUserToken() => TestTokens.Create(_factory.SigningKey, TestTokens.DevUserClaims());

  private SearchCall SetupSearch(SheetSearchResult result)
  {
    SearchCall call = new();
    _factory.Search
      .Setup(s => s.SearchSheetsAsync(It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .Callback<string, IEnumerable<string>, int, int, CancellationToken>((query, tokens, offset, limit, _) =>
      {
        call.Query = query;
        call.Tokens = tokens.ToArray();
        call.Offset = offset;
        call.Limit = limit;
      })
      .ReturnsAsync(result);
    return call;
  }

  private void VerifyNotSearched()
  {
    _factory.Search.Verify(
      s => s.SearchSheetsAsync(It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
      Times.Never);
  }

  private async Task<HttpResponseMessage> GetAsync(string pathAndQuery, string? token)
  {
    HttpClient client = _factory.CreateClient();
    using (HttpRequestMessage request = new(HttpMethod.Get, pathAndQuery))
    {
      if (token is not null)
      {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
      }

      return await client.SendAsync(request);
    }
  }

  /// <summary>The arguments the endpoint passed to the mocked search.</summary>
  private sealed class SearchCall
  {
    public string? Query { get; set; }

    public string[] Tokens { get; set; } = [];

    public int Offset { get; set; } = -1;

    public int Limit { get; set; } = -1;
  }
}