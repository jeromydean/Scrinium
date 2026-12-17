using Scrinium.Client.Authentication;

namespace Scrinium.Client.Tests.Authentication;

public class IdTokenClaimsTests
{
  [Fact]
  public void ReadPreferredUsername_ClaimPresent_ReturnsIt()
  {
    Assert.Equal("devuser", IdTokenClaims.ReadPreferredUsername(TestTokens.IdToken("devuser")));
  }

  [Fact]
  public void ReadPreferredUsername_ClaimMissing_ReturnsNull()
  {
    Assert.Null(IdTokenClaims.ReadPreferredUsername(TestTokens.Jwt(new { sub = "test-subject" })));
  }

  [Fact]
  public void ReadPreferredUsername_ClaimNotAString_ReturnsNull()
  {
    Assert.Null(IdTokenClaims.ReadPreferredUsername(TestTokens.Jwt(new { preferred_username = 42 })));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("not-a-jwt")]
  [InlineData("a.b")]
  [InlineData("a.!!!not-base64!!!.c")]
  [InlineData("a.bm90IGpzb24.c")] // "not json"
  [InlineData("a.WzFd.c")] // "[1]": JSON but not an object
  public void ReadPreferredUsername_Malformed_ReturnsNull(string? idToken)
  {
    Assert.Null(IdTokenClaims.ReadPreferredUsername(idToken));
  }
}