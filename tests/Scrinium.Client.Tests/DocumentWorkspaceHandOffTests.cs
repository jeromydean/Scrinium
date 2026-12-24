using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5b slice 5: handing a document on so that you can no longer see it closes its tab (choice 9).
public sealed class DocumentWorkspaceHandOffTests
{
  private static readonly Guid BundleId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c1");
  private static readonly Guid SheetId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c2");
  private static readonly Guid CodingId = Guid.Parse("0198a3b4-0000-7000-8000-0000000000d1");

  [Fact]
  public async Task HandedOn_CallerLostSight_ClosesTheTabAndReportsTheTitle()
  {
    Mock<IScriniumApiClient> api = new();
    api.Setup(a => a.GetTagEffectAsync(BundleId, CodingId, false, It.IsAny<CancellationToken>()))
      .ReturnsAsync([new AccessTagEffectLine("caller_loses_sight", "You will no longer see this document", true, null, null, 1)]);
    api.Setup(a => a.RemoveBundleTagAsync(BundleId, CodingId, It.IsAny<CancellationToken>())).ReturnsAsync(new TagRemoval(null, false));
    api.Setup(a => a.GetBundleSheetsAsync(BundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(BundleId, 10423, [new BundleSheet(SheetId, 1)]));
    DocumentWorkspaceViewModel workspace = new(api.Object, TestPreferences.Service());
    await workspace.OpenAsync(BundleId, SheetId);
    DocumentViewModel document = Assert.Single(workspace.Documents);
    document.Inspector.Properties.Load(Details());
    string? reported = null;
    workspace.DocumentHandedOn += (_, title) => reported = title;

    Task removing = document.Inspector.Properties.RemoveTagCommand.ExecuteAsync(document.Inspector.Properties.Tags[0]);
    document.Inspector.Properties.Notice.ConfirmCommand.Execute(null);
    await removing;

    Assert.Empty(workspace.Documents);
    Assert.Equal(document.FullTitle, reported);
  }

  [Fact]
  public void HandedOnNote_Title_SaysTheDocumentWasHandedOn()
  {
    Assert.Equal("You handed \u2018Invoice 10423\u2019 on; you can no longer see it", MainWindowViewModel.HandedOnNote("Invoice 10423"));
  }

  private static BundleDetails Details() =>
    new(
      BundleId,
      10423,
      null,
      "Invoice 10423",
      DateTimeOffset.UnixEpoch,
      BundleDetails.CreatedByYou,
      1,
      [new BundleFile(Guid.NewGuid(), "Invoice.pdf", "application/pdf", 100, 1)],
      new PageTextCounts(1, 0, 0),
      new AccessSummary(1, 0, 0, 0),
      Tags: [new BundleTag(CodingId, "Coding", "teal", false, true, TagKinds.Access)],
      PropertiesVersion: 1,
      CanEdit: true);
}