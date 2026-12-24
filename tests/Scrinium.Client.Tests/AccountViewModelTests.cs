using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Account;
using Scrinium.Client.Api;
using Scrinium.Client.Authentication;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class AccountViewModelTests
{
  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly Mock<IAuthenticationService> _authentication = new();
  private readonly FakeTimeProvider _time = new(TestProfiles.CheckedAt);
  private readonly AccountViewModel _account;

  public AccountViewModelTests()
  {
    _authentication.Setup(a => a.IsSignedIn).Returns(true);
    _authentication.Setup(a => a.CurrentUser).Returns("jane.doe");
    _account = new AccountViewModel(_api.Object, _authentication.Object, _time);
  }

  [Fact]
  public async Task LoadCommand_Answer_ShowsTheProfileAndRaisesProfileLoaded()
  {
    UserProfile jane = TestProfiles.Jane();
    _api.Setup(c => c.GetMeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(jane);
    UserProfile? raised = null;
    _account.ProfileLoaded += (_, profile) => raised = profile;

    await _account.LoadCommand.ExecuteAsync(null);

    Assert.Same(jane, raised);
    Assert.Equal(("Jane Doe", "JD", "jane@example.com", "Signed in through keycloak"), (_account.Name, _account.Initials, _account.Email, _account.ProviderText));
    Assert.Equal(["engineering", "scrinium-users"], _account.Groups);
    Assert.Equal([new AccountRoleItem("Contributor", "through scrinium-users")], _account.Roles);
    Assert.Equal([PermissionText.Everyone, "Upload documents"], _account.Abilities);
    Assert.Equal("Access last checked today at 14:32", _account.CheckedText);
    Assert.Equal(AccountText.Details(jane), _account.DetailsText);
    Assert.False(_account.HasNoGroups || _account.HasNoRoles || _account.HasError);
  }

  [Fact]
  public async Task LoadCommand_NoGroupsAndOnlyTheUserRole_SaysSo()
  {
    _api.Setup(c => c.GetMeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(TestProfiles.With("loner"));

    await _account.LoadCommand.ExecuteAsync(null);

    Assert.True(_account.HasNoGroups);
    Assert.True(_account.HasNoRoles);
    Assert.Empty(_account.Roles);
    Assert.Equal([PermissionText.Everyone], _account.Abilities);
    Assert.False(_account.HasEmail || _account.HasProvider);
  }

  [Fact]
  public void Profile_NotLoadedYet_ShowsTheUserNameAndNothingElse()
  {
    Assert.Equal("jane.doe", _account.Name);
    Assert.False(_account.HasProfile || _account.HasNoGroups || _account.HasNoRoles);
    Assert.Empty(_account.Abilities);
    Assert.Null(_account.CheckedText);
    Assert.Equal(string.Empty, _account.DetailsText);
  }

  [Fact]
  public async Task LoadCommand_Fails_KeepsTheProfileAndShowsTheError()
  {
    UserProfile jane = TestProfiles.Jane();
    _account.SetProfile(jane);
    _api.Setup(c => c.GetMeAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new ScriniumApiException("The API can't be reached."));

    await _account.LoadCommand.ExecuteAsync(null);

    Assert.Same(jane, _account.Profile);
    Assert.Equal("The API can't be reached.", _account.Error);
  }

  [Fact]
  public async Task LoadCommand_AfterAFailure_ClearsTheError()
  {
    _api.SetupSequence(c => c.GetMeAsync(It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API can't be reached."))
      .ReturnsAsync(TestProfiles.Jane());
    await _account.LoadCommand.ExecuteAsync(null);

    await _account.LoadCommand.ExecuteAsync(null);

    Assert.False(_account.HasError);
  }

  [Fact]
  public async Task LoadCommand_SignedOut_AsksNothing()
  {
    _authentication.Setup(a => a.IsSignedIn).Returns(false);

    await _account.LoadCommand.ExecuteAsync(null);

    _api.Verify(c => c.GetMeAsync(It.IsAny<CancellationToken>()), Times.Never);
  }

  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public async Task Clear_DuringALoad_DropsTheAnswerOrFailure(bool fails)
  {
    TaskCompletionSource<UserProfile> answer = new();
    _api.Setup(c => c.GetMeAsync(It.IsAny<CancellationToken>())).Returns(answer.Task);
    int loaded = 0;
    int cleared = 0;
    _account.ProfileLoaded += (_, _) => loaded++;
    _account.Cleared += (_, _) => cleared++;
    Task loading = _account.LoadCommand.ExecuteAsync(null);

    _account.Clear();
    if (fails)
    {
      answer.SetException(new ScriniumApiException("Sign in again."));
    }
    else
    {
      answer.SetResult(TestProfiles.Jane());
    }

    await loading;

    Assert.Equal((0, 1), (loaded, cleared));
    Assert.Null(_account.Profile);
    Assert.False(_account.HasError);
  }

  [Fact]
  public async Task RefreshAccessCommand_Renewed_LoadsAgain()
  {
    TaskCompletionSource<bool> renewal = new();
    _authentication.Setup(a => a.RenewAsync(It.IsAny<CancellationToken>())).Returns(renewal.Task);
    _api.Setup(c => c.GetMeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(TestProfiles.Jane());

    Task refreshing = _account.RefreshAccessCommand.ExecuteAsync(null);

    Assert.False(_account.RefreshAccessCommand.CanExecute(null));
    _api.Verify(c => c.GetMeAsync(It.IsAny<CancellationToken>()), Times.Never);
    renewal.SetResult(true);
    await refreshing;
    Assert.True(_account.RefreshAccessCommand.CanExecute(null));
    Assert.Equal("Jane Doe", _account.Name);
    Assert.False(_account.HasError);
  }

  [Fact]
  public async Task RefreshAccessCommand_NotRenewed_KeepsTheProfileAndSaysSo()
  {
    UserProfile jane = TestProfiles.Jane();
    _account.SetProfile(jane);
    _authentication.Setup(a => a.RenewAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);

    await _account.RefreshAccessCommand.ExecuteAsync(null);

    Assert.Equal(AccountViewModel.RefreshFailedMessage, _account.Error);
    Assert.Same(jane, _account.Profile);
    _api.Verify(c => c.GetMeAsync(It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task RefreshAccessCommand_OldLoadAnswersLate_IsDropped()
  {
    TaskCompletionSource<UserProfile> old = new();
    UserProfile fresh = TestProfiles.Jane();
    _api.SetupSequence(c => c.GetMeAsync(It.IsAny<CancellationToken>())).Returns(old.Task).ReturnsAsync(fresh);
    _authentication.Setup(a => a.RenewAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
    Task loading = _account.LoadCommand.ExecuteAsync(null);

    await _account.RefreshAccessCommand.ExecuteAsync(null);
    old.SetResult(TestProfiles.With("old answer"));
    await loading;

    Assert.Same(fresh, _account.Profile);
  }

  [Fact]
  public async Task RefreshAccessCommand_SignedOutMeanwhile_ShowsNoError()
  {
    TaskCompletionSource<bool> renewal = new();
    _authentication.Setup(a => a.RenewAsync(It.IsAny<CancellationToken>())).Returns(renewal.Task);
    Task refreshing = _account.RefreshAccessCommand.ExecuteAsync(null);

    _account.Clear();
    renewal.SetResult(false);
    await refreshing;

    Assert.False(_account.HasError);
  }

  [Fact]
  public async Task CopyText_CopiedThenReloadedOrClosed_StartsOver()
  {
    Assert.Equal("Copy details", _account.CopyText);
    _account.MarkCopied();
    Assert.Equal("Copied", _account.CopyText);

    await _account.LoadCommand.ExecuteAsync(null);
    Assert.Equal("Copy details", _account.CopyText);

    _account.MarkCopied();
    _account.OnWindowClosed();
    Assert.Equal("Copy details", _account.CopyText);
  }

  [Fact]
  public void Constructor_NullArguments_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new AccountViewModel(null!, _authentication.Object, _time)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new AccountViewModel(_api.Object, null!, _time)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => new AccountViewModel(_api.Object, _authentication.Object, null!)); // null! tests the guard.
  }
}