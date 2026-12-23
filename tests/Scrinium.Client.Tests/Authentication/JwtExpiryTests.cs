using Scrinium.Client.Authentication;

namespace Scrinium.Client.Tests.Authentication;

public class JwtExpiryTests
{
  [Fact]
  public void Read_JwtWithExp_ReturnsIt()
  {
    string token = TestTokens.Jwt(new Dictionary<string, object> { ["exp"] = 1_798_000_000L, ["typ"] = "Refresh" });

    Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_798_000_000), JwtExpiry.Read(token));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("opaque-refresh-token")]
  [InlineData("a.b")]
  [InlineData("a.!!!.c")]
  [InlineData("a.bm90IGpzb24.c")]
  public void Read_NotAJwt_ReturnsNull(string? token)
  {
    Assert.Null(JwtExpiry.Read(token));
  }

  [Theory]
  [InlineData("{\"sub\":\"x\"}")]
  [InlineData("{\"exp\":\"soon\"}")]
  [InlineData("{\"exp\":-5}")]
  [InlineData("{\"exp\":1.5}")]
  [InlineData("[1,2]")]
  [InlineData("{\"exp\":99999999999999999}")]
  public void Read_NoUsableExp_ReturnsNull(string payload)
  {
    string token = "e30." + System.Buffers.Text.Base64Url.EncodeToString(System.Text.Encoding.UTF8.GetBytes(payload)) + ".sig";

    Assert.Null(JwtExpiry.Read(token));
  }
}