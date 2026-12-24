using Scrinium.Client.Account;
using Scrinium.Core.Security;

namespace Scrinium.Client.Tests.Account;

public sealed class PermissionTextTests
{
  public static TheoryData<string> PeoplesPermissions => new(Permissions.All.Where(p => p != Permissions.UploadsService));

  [Theory]
  [MemberData(nameof(PeoplesPermissions))]
  public void For_EveryPermissionAPersonCanHave_IsASentence(string permission)
  {
    string text = PermissionText.For(permission);

    Assert.NotEqual(permission, text);
    Assert.Contains(' ', text);
  }

  [Theory]
  [InlineData("documents.upload", "Upload documents")]
  [InlineData("metadata.manage", "Manage tags and document types")]
  [InlineData("access.manage-any", "Change who can open any document")]
  [InlineData("reports.export", "reports.export")]
  public void For_KnownOrUnknown_ReturnsTheSentenceOrTheKey(string permission, string expected)
  {
    Assert.Equal(expected, PermissionText.For(permission));
  }

  [Fact]
  public void For_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => PermissionText.For(null!)); // null! tests the guard.
  }
}