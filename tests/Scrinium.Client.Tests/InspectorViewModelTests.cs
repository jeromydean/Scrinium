using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Inspecting;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class InspectorViewModelTests
{
  private static readonly Guid BundleId = Guid.Parse("55555555-5555-5555-5555-555555555555");
  private static readonly Guid FirstSheet = Guid.Parse("66666666-6666-6666-6666-666666666661");
  private static readonly Guid SecondSheet = Guid.Parse("66666666-6666-6666-6666-666666666662");

  private readonly Mock<IScriniumApiClient> _api = new();
  private readonly FakeTimeProvider _time = new();

  [Fact]
  public async Task LoadAsync_Answers_FillsTitleStatusDocumentRowsMetadataAndAccess()
  {
    AnswerDetails();
    AnswerMetadata(Pairs(3));
    using InspectorViewModel inspector = Create();

    await inspector.LoadAsync();

    Assert.Equal("Lease agreement", inspector.Title);
    Assert.Equal("Text: 2 sheets text layer, 1 OCR", inspector.StatusLine);
    Assert.Equal(
      [
        new InspectorRow("Number", "10423"),
        new InspectorRow("File", "Lease.pdf · 2 KB"),
        new InspectorRow("Sheets", "3"),
        new InspectorRow("Uploaded", "19 Dec 2026, 09:00 by you"),
        new InspectorRow("Text source", "Text layer: 2 sheets · OCR: 1 sheet"),
      ],
      inspector.DocumentRows);
    Assert.Equal(3, inspector.MetadataRows.Count);
    Assert.Equal("Open file metadata", inspector.MetadataLinkText);
    Assert.Equal("Shared with 1 person and 2 roles", inspector.AccessSentence);
    Assert.False(inspector.IsLoading);
  }

  [Fact]
  public async Task LoadAsync_Answers_LoadsThePropertiesAndTheAddableTagsWithWrite()
  {
    _api.Setup(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(Details() with { CanEdit = true, Title = "Lease agreement" });
    AnswerMetadata(Pairs(1));
    using InspectorViewModel inspector = Create();

    await inspector.LoadAsync();

    Assert.True(inspector.Properties.IsLoaded);
    Assert.Equal("Lease agreement", inspector.Properties.StoredTitle);
    _api.Verify(a => a.GetAddableTagsAsync(BundleId, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task IsActive_AfterLoad_ReloadsThePropertiesEachTimeAndNotOtherwise()
  {
    AnswerDetails();
    AnswerMetadata(Pairs(1));
    using InspectorViewModel inspector = Create();
    await inspector.LoadAsync();
    _api.Verify(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>()), Times.Once);

    inspector.IsActive = true;
    inspector.IsActive = false;
    inspector.IsActive = true;

    _api.Verify(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>()), Times.Exactly(3));
  }

  [Fact]
  public async Task PropertiesTitleSaved_UpdatesTheHeaderAndTheDetailsTitle()
  {
    _api.Setup(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(Details() with { CanEdit = true });
    AnswerMetadata(Pairs(1));
    using InspectorViewModel inspector = Create();
    await inspector.LoadAsync();
    _api.Setup(a => a.UpdateBundlePropertiesAsync(BundleId, 1, It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundlePropertiesSave(new BundleProperties(2, "Office lease", null, null, "You"), false));
    await inspector.Properties.StartEditTitleCommand.ExecuteAsync(null);
    inspector.Properties.TitleText = "Office lease";

    await inspector.Properties.CommitTitleCommand.ExecuteAsync(null);

    Assert.Equal("Office lease", inspector.Title);
    Assert.Equal("Office lease", inspector.Details?.Title);
    Assert.Equal("Office lease", inspector.Details?.DisplayTitle);
  }

  [Fact]
  public async Task LoadAsync_TenKeys_ShowsSixAndTheWindowGetsAll()
  {
    AnswerDetails();
    AnswerMetadata(Pairs(10));
    using InspectorViewModel inspector = Create();
    await inspector.LoadAsync();

    Assert.Equal(InspectorFormat.MetadataRowsShown, inspector.MetadataRows.Count);
    Assert.Equal("Show all 10 keys", inspector.MetadataLinkText);

    FileMetadataViewModel? metadata = inspector.CreateFileMetadata();

    Assert.NotNull(metadata);
    Assert.Equal(BundleId, metadata.BundleId);
    Assert.Equal("File metadata · Lease agreement", metadata.WindowTitle);
    Assert.Equal(10, metadata.Rows.Count);
    Assert.Equal(InspectorFormat.MetadataRowsShown, inspector.MetadataRows.Count);
  }

  [Fact]
  public async Task LoadAsync_NoMetadata_SaysTheFileHasNone()
  {
    AnswerDetails();
    AnswerMetadata([]);
    using InspectorViewModel inspector = Create();

    await inspector.LoadAsync();

    Assert.True(inspector.HasNoMetadata);
    Assert.False(inspector.HasMetadata);
    Assert.Null(inspector.CreateFileMetadata());
  }

  [Fact]
  public async Task LoadAsync_TwoFiles_ListsBothAndHeadsEachFilesMetadata()
  {
    AnswerDetails(files: [new BundleFile(Guid.NewGuid(), "A.pdf", "application/pdf", 10, 1), new BundleFile(Guid.NewGuid(), "B.pdf", "application/pdf", 20, 1)]);
    _api.Setup(a => a.GetBundleMetadataAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleMetadata(BundleId,
    [
      new FileMetadata(Guid.NewGuid(), "A.pdf", [new MetadataPair("title", "A")]),
      new FileMetadata(Guid.NewGuid(), "B.pdf", [new MetadataPair("title", "B")]),
    ]));
    using InspectorViewModel inspector = Create();

    await inspector.LoadAsync();

    Assert.Equal(["Number", "Files", "Files", "Sheets", "Uploaded", "Text source"], inspector.DocumentRows.Select(r => r.Label));
    Assert.Equal(
      [new InspectorRow("File", "A.pdf"), new InspectorRow("Title", "A"), new InspectorRow("File", "B.pdf"), new InspectorRow("Title", "B")],
      inspector.MetadataRows);
    Assert.Equal(2, inspector.MetadataKeyCount);
    Assert.Equal(
      [new FileMetadataRow("A.pdf", "Title", "A", "title"), new FileMetadataRow("B.pdf", "Title", "B", "title")],
      inspector.CreateFileMetadata()?.Rows);
  }

  [Fact]
  public async Task LoadAsync_CalledTwice_LoadsOnce()
  {
    AnswerDetails();
    AnswerMetadata([]);
    using InspectorViewModel inspector = Create();

    await inspector.LoadAsync();
    await inspector.LoadAsync();

    _api.Verify(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task LoadAsync_Fails_ShowsTheErrorAndTriesAgainNextTime()
  {
    _api.SetupSequence(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API cannot be reached."))
      .ReturnsAsync(Details());
    AnswerMetadata([]);
    using InspectorViewModel inspector = Create();

    await inspector.LoadAsync();
    Assert.Equal("The API cannot be reached.", inspector.Error);
    Assert.Equal(InspectorViewModel.PendingTitle, inspector.Title);

    await inspector.LoadAsync();
    Assert.Null(inspector.Error);
    Assert.Equal("Lease agreement", inspector.Title);
  }

  [Fact]
  public async Task ShowPageAsync_TextTabNotShown_FetchesNothingUntilItIs()
  {
    AnswerText(FirstSheet, "First page", SheetText.TextLayerSource);
    using InspectorViewModel inspector = Create();
    inspector.IsActive = true;

    await inspector.ShowPageAsync(FirstSheet);
    _api.Verify(a => a.GetSheetTextAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);

    await inspector.SelectTabCommand.ExecuteAsync(InspectorTab.Text);

    Assert.Equal("First page", inspector.PageText);
    Assert.Equal(InspectorFormat.FromTextLayer, inspector.PageTextSource);
    Assert.True(inspector.HasPageText);
  }

  [Fact]
  public async Task ShowPageAsync_TextTabOpen_FollowsThePage()
  {
    AnswerText(FirstSheet, "First page", SheetText.TextLayerSource);
    AnswerText(SecondSheet, "Second page", SheetText.OcrSource);
    using InspectorViewModel inspector = await CreateWithTextTabAsync();

    await inspector.ShowPageAsync(FirstSheet);
    Assert.Equal("First page", inspector.PageText);

    await inspector.ShowPageAsync(SecondSheet);
    Assert.Equal("Second page", inspector.PageText);
    Assert.Equal(InspectorFormat.FromOcr, inspector.PageTextSource);
  }

  [Fact]
  public async Task ShowPageAsync_AnswerForAnEarlierPageArrivesLast_IsDropped()
  {
    TaskCompletionSource<SheetText> slow = new();
    _api.Setup(a => a.GetSheetTextAsync(FirstSheet, It.IsAny<CancellationToken>())).Returns(slow.Task);
    AnswerText(SecondSheet, "Second page", SheetText.TextLayerSource);
    using InspectorViewModel inspector = await CreateWithTextTabAsync();

    Task first = inspector.ShowPageAsync(FirstSheet);
    await inspector.ShowPageAsync(SecondSheet);
    slow.SetResult(new SheetText(FirstSheet, "First page", SheetText.TextLayerSource));
    await first;

    Assert.Equal("Second page", inspector.PageText);
  }

  [Theory]
  [InlineData("", SheetText.TextLayerSource, true, false)]
  [InlineData(null, SheetText.PendingSource, false, false)]
  public async Task ShowPageAsync_EmptyOrPendingText_SaysSo(string? text, string source, bool expectedEmpty, bool expectedHasText)
  {
    AnswerText(FirstSheet, text, source);
    using InspectorViewModel inspector = await CreateWithTextTabAsync();

    await inspector.ShowPageAsync(FirstSheet);

    Assert.Equal(expectedEmpty, inspector.IsPageTextEmpty);
    Assert.Equal(expectedHasText, inspector.HasPageText);
    Assert.Equal(InspectorFormat.TextSource(source), inspector.PageTextSource);
  }

  [Fact]
  public async Task ShowPageAsync_TextFails_ShowsTheErrorAndTriesAgainOnTheSamePage()
  {
    _api.SetupSequence(a => a.GetSheetTextAsync(FirstSheet, It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("Not found.", System.Net.HttpStatusCode.NotFound))
      .ReturnsAsync(new SheetText(FirstSheet, "First page", SheetText.TextLayerSource));
    using InspectorViewModel inspector = await CreateWithTextTabAsync();

    await inspector.ShowPageAsync(FirstSheet);
    Assert.Equal("Not found.", inspector.PageTextError);

    await inspector.ShowPageAsync(FirstSheet);
    Assert.Equal("First page", inspector.PageText);
    Assert.Null(inspector.PageTextError);
  }

  private static List<MetadataPair> Pairs(int count) =>
    Enumerable.Range(0, count).Select(i => new MetadataPair("custom.key" + i, "value " + i)).ToList();

  [Fact]
  public async Task SelectTab_AccessForSomeoneWithManage_LoadsTheAccessList()
  {
    _api.Setup(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(Details() with { CanManageAccess = true });
    AnswerMetadata([]);
    _api.Setup(a => a.GetBundleAccessAsync(BundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleAccess([new BundleAccessEntry(Guid.NewGuid(), BundleAccessEntry.UserKind, "Ada", AccessLevels.Manage, BundleAccessEntry.UploadDefaultSource, DateTimeOffset.UnixEpoch)]));
    using InspectorViewModel inspector = Create();
    await inspector.LoadAsync();

    await inspector.SelectTabCommand.ExecuteAsync(InspectorTab.Access);

    Assert.True(inspector.CanManageAccess);
    Assert.Equal("Ada", Assert.Single(inspector.AccessList.Entries).DisplayName);
  }

  [Fact]
  public async Task AccessListSaved_RemovingTheGroup_UpdatesTheSummarySentence()
  {
    Guid owner = Guid.NewGuid();
    Guid staff = Guid.NewGuid();
    BundleAccessEntry ownerEntry = new(owner, BundleAccessEntry.UserKind, "Ada", AccessLevels.Manage, BundleAccessEntry.UploadDefaultSource, DateTimeOffset.UnixEpoch);
    _api.Setup(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(Details() with { CanManageAccess = true, Access = new AccessSummary(1, 1, 0, 0) });
    AnswerMetadata([]);
    _api.Setup(a => a.GetBundleAccessAsync(BundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleAccess([ownerEntry, new BundleAccessEntry(staff, BundleAccessEntry.GroupKind, "Staff", AccessLevels.Read, BundleAccessEntry.UploadDefaultSource, DateTimeOffset.UnixEpoch)]));
    _api.Setup(a => a.UpdateBundleAccessAsync(BundleId, It.IsAny<IReadOnlyList<AccessChange>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleAccess([ownerEntry]));
    using InspectorViewModel inspector = Create();
    await inspector.LoadAsync();
    await inspector.SelectTabCommand.ExecuteAsync(InspectorTab.Access);
    Assert.Equal("Shared with 1 person and 1 group", inspector.AccessSentence);

    await inspector.AccessList.RemoveCommand.ExecuteAsync(inspector.AccessList.Entries[1]);

    Assert.Equal("Shared with 1 person", inspector.AccessSentence);
  }

  [Fact]
  public async Task SelectTab_AccessForSomeoneWithoutManage_ShowsOnlyTheSummary()
  {
    AnswerDetails();
    AnswerMetadata([]);
    using InspectorViewModel inspector = Create();
    await inspector.LoadAsync();

    await inspector.SelectTabCommand.ExecuteAsync(InspectorTab.Access);

    Assert.False(inspector.CanManageAccess);
    Assert.False(inspector.AccessList.IsLoaded);
    _api.Verify(a => a.GetBundleAccessAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task ShowPageAsync_PageWithBarcodes_ListsThemAndClearsThemOnAPageWithout()
  {
    _api.Setup(a => a.GetSheetTextAsync(FirstSheet, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SheetText(FirstSheet, "First page", SheetText.TextLayerSource) { Barcodes = [new("code128", "INV-1"), new("qr", "https://example.com/1")] });
    AnswerText(SecondSheet, "Second page", SheetText.TextLayerSource);
    using InspectorViewModel inspector = await CreateWithTextTabAsync();

    await inspector.ShowPageAsync(FirstSheet);
    Assert.True(inspector.HasPageBarcodes);
    Assert.Equal([("Code 128", "INV-1"), ("QR code", "https://example.com/1")], inspector.PageBarcodes.Select(b => (b.TypeText, b.Value)));

    await inspector.ShowPageAsync(SecondSheet);
    Assert.False(inspector.HasPageBarcodes);
    Assert.Empty(inspector.PageBarcodes);
  }

  [Fact]
  public async Task MarkPageTextCopied_CurrentPage_SaysCopiedForTwoSeconds()
  {
    using InspectorViewModel inspector = await CreateWithPageAsync();
    Assert.Equal("Copy", inspector.CopyText);
    Assert.Equal("Copy the sheet's text", inspector.CopyAccessibleName);

    inspector.MarkPageTextCopied(FirstSheet);

    Assert.True(inspector.IsPageTextCopied);
    Assert.Equal("Copied", inspector.CopyText);
    Assert.Equal("Sheet text copied", inspector.CopyAccessibleName);
    _time.Advance(InspectorViewModel.CopiedDuration - TimeSpan.FromMilliseconds(1));
    Assert.True(inspector.IsPageTextCopied);
    _time.Advance(TimeSpan.FromMilliseconds(1));
    await inspector.CopiedExpiry;
    Assert.False(inspector.IsPageTextCopied);
    Assert.Equal("Copy", inspector.CopyText);
  }

  [Fact]
  public async Task MarkPageTextCopied_AgainWhileCopied_StartsTheTimeAgain()
  {
    using InspectorViewModel inspector = await CreateWithPageAsync();
    inspector.MarkPageTextCopied(FirstSheet);
    Task firstExpiry = inspector.CopiedExpiry;
    _time.Advance(TimeSpan.FromSeconds(1.5));

    inspector.MarkPageTextCopied(FirstSheet);
    await firstExpiry;
    _time.Advance(TimeSpan.FromSeconds(1.5));

    Assert.True(inspector.IsPageTextCopied);
    _time.Advance(TimeSpan.FromSeconds(0.5));
    await inspector.CopiedExpiry;
    Assert.False(inspector.IsPageTextCopied);
  }

  [Theory]
  [InlineData(InspectorTab.Text)]
  [InlineData(InspectorTab.Details)]
  public async Task ShowPageAsync_AnotherPageWhileCopied_EndsCopiedAtOnce(InspectorTab tab)
  {
    using InspectorViewModel inspector = await CreateWithPageAsync();
    inspector.MarkPageTextCopied(FirstSheet);
    await inspector.SelectTabCommand.ExecuteAsync(tab);

    await inspector.ShowPageAsync(SecondSheet);

    Assert.False(inspector.IsPageTextCopied);
    await inspector.CopiedExpiry;
  }

  [Fact]
  public async Task MarkPageTextCopied_AnotherPageShownMeanwhile_StaysCopy()
  {
    using InspectorViewModel inspector = await CreateWithPageAsync();
    await inspector.ShowPageAsync(SecondSheet);

    inspector.MarkPageTextCopied(FirstSheet);

    Assert.False(inspector.IsPageTextCopied);
  }

  [Fact]
  public void MarkPageTextCopied_NoPage_StaysCopy()
  {
    using InspectorViewModel inspector = Create();

    inspector.MarkPageTextCopied(null);

    Assert.False(inspector.IsPageTextCopied);
  }

  [Fact]
  public async Task Dispose_WhileCopied_EndsItAndNothingRunsAfter()
  {
    InspectorViewModel inspector = await CreateWithPageAsync();
    inspector.MarkPageTextCopied(FirstSheet);

    inspector.Dispose();

    Assert.False(inspector.IsPageTextCopied);
    await inspector.CopiedExpiry;
    List<string?> changes = [];
    inspector.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
    _time.Advance(InspectorViewModel.CopiedDuration);
    inspector.MarkPageTextCopied(FirstSheet);
    Assert.Empty(changes);
  }

  private static BundleDetails Details(IReadOnlyList<BundleFile>? files = null) =>
    new(BundleId, 10423, "Lease agreement", "Lease agreement", new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero), BundleDetails.CreatedByYou, 3,
      files ?? [new BundleFile(Guid.NewGuid(), "Lease.pdf", "application/pdf", 2048, 3)], new PageTextCounts(2, 1, 0), new AccessSummary(1, 0, 2, 0));

  private void AnswerDetails(IReadOnlyList<BundleFile>? files = null) =>
    _api.Setup(a => a.GetBundleDetailsAsync(BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(Details(files));

  private void AnswerMetadata(IReadOnlyList<MetadataPair> pairs) =>
    _api.Setup(a => a.GetBundleMetadataAsync(BundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleMetadata(BundleId, [new FileMetadata(Guid.NewGuid(), "Lease.pdf", pairs)]));

  private void AnswerText(Guid sheetId, string? text, string source) =>
    _api.Setup(a => a.GetSheetTextAsync(sheetId, It.IsAny<CancellationToken>())).ReturnsAsync(new SheetText(sheetId, text, source));

  private InspectorViewModel Create() => new(_api.Object, BundleId, TimeZoneInfo.Utc, _time);

  private async Task<InspectorViewModel> CreateWithPageAsync()
  {
    AnswerText(FirstSheet, "First page", "TextLayer");
    AnswerText(SecondSheet, "Second page", "TextLayer");
    InspectorViewModel inspector = await CreateWithTextTabAsync();
    await inspector.ShowPageAsync(FirstSheet);
    return inspector;
  }

  private async Task<InspectorViewModel> CreateWithTextTabAsync()
  {
    InspectorViewModel inspector = Create();
    inspector.IsActive = true;
    await inspector.SelectTabCommand.ExecuteAsync(InspectorTab.Text);
    return inspector;
  }
}