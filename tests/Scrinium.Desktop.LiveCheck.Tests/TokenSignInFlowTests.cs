using Scrinium.Client.Authentication;

namespace Scrinium.Desktop.LiveCheck.Tests;

public sealed class TokenSignInFlowTests
{
  [Fact]
  public async Task SignInAsync_Token_ReturnsItAsAccessAndIdTokenWithoutExpiry()
  {
    TokenSignInFlow flow = new("header.payload.signature");

    SignInResult result = await flow.SignInAsync(TestContext.Current.CancellationToken);

    Assert.Equal(new SignInResult("header.payload.signature", null, "header.payload.signature"), result);
  }

  [Fact]
  public async Task SignInAsync_WithRefreshToken_ReturnsItWithAShortLifetime()
  {
    TokenSignInFlow flow = new("header.payload.signature", "refresh-123");

    SignInResult result = await flow.SignInAsync(TestContext.Current.CancellationToken);

    Assert.Equal(new SignInResult("header.payload.signature", TokenSignInFlow.ShortLifetime, "header.payload.signature", "refresh-123"), result);
    Assert.True(TokenSignInFlow.ShortLifetime < AuthenticationService.RenewalMargin);
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public async Task SignInAsync_BlankRefreshToken_IsLikeNone(string refreshToken)
  {
    SignInResult result = await new TokenSignInFlow("t", refreshToken).SignInAsync(TestContext.Current.CancellationToken);

    Assert.Null(result.RefreshToken);
    Assert.Null(result.ExpiresIn);
  }

  [Fact]
  public async Task SignInAsync_Cancelled_Throws()
  {
    TokenSignInFlow flow = new("t");
    using (CancellationTokenSource cancelled = new())
    {
      await cancelled.CancelAsync();

      await Assert.ThrowsAnyAsync<OperationCanceledException>(() => flow.SignInAsync(cancelled.Token));
    }
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public void Constructor_EmptyToken_Throws(string token)
  {
    Assert.Throws<ArgumentException>(() => new TokenSignInFlow(token));
  }

  [Fact]
  public async Task NoFilePicker_PickFilesAsync_PicksNothing()
  {
    Assert.Empty(await new NoFilePicker().PickFilesAsync(TestContext.Current.CancellationToken));
  }
}