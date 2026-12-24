using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// POC-5b slice 5: bulk Tag with Access tags: the summed "what changes" notice before applying.
public sealed class BulkEditAccessTagTests
{
  private static readonly TagSummary Finance = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000a1"), "Finance", "blue", null, false);
  private static readonly TagSummary Coding = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000d1"), "Coding", "teal", null, false, TagKinds.Access);
  private static readonly Guid First = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c1");
  private static readonly Guid Second = Guid.Parse("0198a3b4-0000-7000-8000-0000000000c2");
  private static readonly AccessTagEffectLine Gets = new("gets", "Engineering gets Write on 2 documents", false, "Engineering", "write", 2);

  private readonly FakeTimeProvider _time = new();
  private readonly Mock<IScriniumApiClient> _api = new();

  [Fact]
  public async Task ApplyTags_AccessTagConfirmed_AsksTheSummedEffectThenApplies()
  {
    SearchViewModel search = await SelectedAsync();
    await search.Bulk.OpenTagPopupCommand.ExecuteAsync(null);
    Option(search, Coding).ToggleCommand.Execute(null);
    _api.Setup(c => c.GetBulkTagEffectAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([Gets]);
    AnswerChange(new BulkTagsResult(First, BulkOutcome.Changed, [Coding.Id], [], null), new BulkTagsResult(Second, BulkOutcome.Changed, [Coding.Id], [], null));

    Task applying = search.Bulk.ApplyTagsCommand.ExecuteAsync(null);

    Assert.True(search.Bulk.Notice.IsOpen);
    Assert.Equal(BulkEditViewModel.NoticeHeading, search.Bulk.Notice.Heading);
    Assert.Equal(["Engineering gets Write on 2 documents"], search.Bulk.Notice.Lines.Select(l => l.Text));
    VerifyChanged(Times.Never());
    search.Bulk.Notice.ConfirmCommand.Execute(null);
    await applying;

    VerifyChanged(Times.Once());
    Assert.True(Row(search, First).Tags.Single(t => t.Id == Coding.Id).IsAccess);
  }

  [Fact]
  public async Task ApplyTags_AccessTagCancelled_ChangesNothing()
  {
    SearchViewModel search = await SelectedAsync();
    await search.Bulk.OpenTagPopupCommand.ExecuteAsync(null);
    Option(search, Coding).ToggleCommand.Execute(null);
    _api.Setup(c => c.GetBulkTagEffectAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([Gets]);

    Task applying = search.Bulk.ApplyTagsCommand.ExecuteAsync(null);
    search.Bulk.Notice.CancelCommand.Execute(null);
    await applying;

    VerifyChanged(Times.Never());
    Assert.Null(search.Bulk.ResultText);
  }

  [Fact]
  public async Task ApplyTags_OnlyTags_AppliesWithoutAsking()
  {
    SearchViewModel search = await SelectedAsync();
    await search.Bulk.OpenTagPopupCommand.ExecuteAsync(null);
    Option(search, Finance).ToggleCommand.Execute(null);
    AnswerChange(new BulkTagsResult(First, BulkOutcome.Changed, [Finance.Id], [], null));

    await search.Bulk.ApplyTagsCommand.ExecuteAsync(null);

    _api.Verify(c => c.GetBulkTagEffectAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    VerifyChanged(Times.Once());
  }

  [Fact]
  public async Task ApplyTags_AccessTagThatChangesNothing_AppliesWithoutAsking()
  {
    SearchViewModel search = await SelectedAsync();
    await search.Bulk.OpenTagPopupCommand.ExecuteAsync(null);
    Option(search, Coding).ToggleCommand.Execute(null);
    _api.Setup(c => c.GetBulkTagEffectAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
    AnswerChange(new BulkTagsResult(First, BulkOutcome.Changed, [Coding.Id], [], null));

    await search.Bulk.ApplyTagsCommand.ExecuteAsync(null);

    Assert.False(search.Bulk.Notice.IsOpen);
    VerifyChanged(Times.Once());
  }

  [Fact]
  public async Task ApplyTags_EffectQuestionFails_ShowsTheErrorAndChangesNothing()
  {
    SearchViewModel search = await SelectedAsync();
    await search.Bulk.OpenTagPopupCommand.ExecuteAsync(null);
    Option(search, Coding).ToggleCommand.Execute(null);
    _api.Setup(c => c.GetBulkTagEffectAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new ScriniumApiException("The API can't be reached"));

    await search.Bulk.ApplyTagsCommand.ExecuteAsync(null);

    Assert.Equal("The API can't be reached", search.Bulk.ErrorText);
    VerifyChanged(Times.Never());
  }

  private static BulkTagOption Option(SearchViewModel search, TagSummary tag) => search.Bulk.TagOptions.Single(o => o.Tag.Id == tag.Id);

  private static SearchResultItem Row(SearchViewModel search, Guid bundleId) => search.Results.Single(r => r.BundleId == bundleId);

  private void AnswerChange(params BulkTagsResult[] results) =>
    _api.Setup(c => c.ChangeTagsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(results);

  private void VerifyChanged(Times times) =>
    _api.Verify(c => c.ChangeTagsAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()), times);

  private async Task<SearchViewModel> SelectedAsync()
  {
    _api.Setup(c => c.GetTagsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<TagSummary>([Coding, Finance], "t1"));
    _api.Setup(c => c.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<DocumentTypeSummary>([], "d1"));
    List<SearchHit> hits = [new(First, First, 1, 1, Title: "Document 1"), new(Second, Second, 1, 2, Title: "Document 2")];
    _api.Setup(c => c.SearchAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), It.IsAny<SearchSort>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(2, 0, 50, hits));
    SearchViewModel search = new(_api.Object, _time, new MetadataLists(_api.Object, _time), TestPreferences.Service()) { Query = "invoice" };
    await search.SearchCommand.ExecuteAsync(null);
    search.ToggleSelection(Row(search, First), extendRange: false);
    search.ToggleSelection(Row(search, Second), extendRange: false);
    return search;
  }
}