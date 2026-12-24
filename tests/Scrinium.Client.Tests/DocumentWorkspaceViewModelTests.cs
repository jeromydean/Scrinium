using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.Preferences;
using Scrinium.Client.Viewing;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class DocumentWorkspaceViewModelTests
{
  private readonly Mock<IScriniumApiClient> _apiClient = new();
  private readonly Mock<ILocalPreferencesStore> _store = TestPreferences.Mock();
  private readonly LocalPreferencesService _preferences;
  private readonly DocumentWorkspaceViewModel _workspace;

  public DocumentWorkspaceViewModelTests()
  {
    _apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => PdfOf(id));
    _apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([1]);
    _preferences = new LocalPreferencesService(_store.Object);
    _workspace = new DocumentWorkspaceViewModel(_apiClient.Object, _preferences);
  }

  [Fact]
  public void NewWorkspace_NothingOpen_SearchIsActive()
  {
    Assert.Empty(_workspace.Documents);
    Assert.Null(_workspace.ActiveDocument);
    Assert.True(_workspace.IsSearchActive);
    Assert.False(_workspace.HasDocuments);
    Assert.Null(_workspace.LastActiveDocument);
  }

  [Fact]
  public async Task OpenAsync_NewBundle_AddsAndActivatesADocumentAtThatSheet()
  {
    List<Guid> sheets = Bundle(10423, 3);
    List<string> changed = [];
    _workspace.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? string.Empty);

    await _workspace.OpenAsync(sheets[0], sheets[1]);

    DocumentViewModel document = Assert.Single(_workspace.Documents);
    Assert.Same(document, _workspace.ActiveDocument);
    Assert.False(_workspace.IsSearchActive);
    Assert.True(_workspace.HasDocuments);
    Assert.Equal(sheets[0], document.BundleId);
    Assert.Equal("Document 10423", document.Title);
    Assert.Equal("Page 2 of 3", document.PageLabel);
    Assert.Contains(nameof(DocumentWorkspaceViewModel.ActiveDocument), changed);
    Assert.Contains(nameof(DocumentWorkspaceViewModel.IsSearchActive), changed);
    Assert.Contains(nameof(DocumentWorkspaceViewModel.HasDocuments), changed);
    Assert.Contains(nameof(DocumentWorkspaceViewModel.DocumentCount), changed);
    Assert.Equal(1, _workspace.DocumentCount);
  }

  [Fact]
  public async Task Activate_DocumentWhoseFactsLoaded_ReloadsItsProperties()
  {
    List<Guid> first = Bundle(10423, 1);
    List<Guid> second = Bundle(10424, 1);
    _apiClient.Setup(c => c.GetBundleDetailsAsync(first[0], It.IsAny<CancellationToken>())).ReturnsAsync(
      new BundleDetails(first[0], 10423, null, "Document 10423", DateTimeOffset.UnixEpoch, BundleDetails.CreatedByYou, 1, [], new PageTextCounts(1, 0, 0), new AccessSummary(1, 0, 0, 0)));
    await _workspace.OpenAsync(first[0], first[0]);
    DocumentViewModel document = _workspace.Documents[0];
    await document.Inspector.LoadAsync();
    await _workspace.OpenAsync(second[0], second[0]);
    _apiClient.Invocations.Clear();

    _workspace.Activate(document);

    _apiClient.Verify(c => c.GetBundleDetailsAsync(first[0], It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task TagChipInAnInspector_Clicked_RaisesTagFilterRequested()
  {
    List<Guid> sheets = Bundle(10423, 1);
    await _workspace.OpenAsync(sheets[0], sheets[0]);
    Scrinium.Client.Metadata.TagChipItem? requested = null;
    _workspace.TagFilterRequested += (_, tag) => requested = tag;
    PropertyTagItem tag = new(Guid.NewGuid(), "Finance", Scrinium.Client.Metadata.TagPalette.Find("teal"), CanRemove: true);

    _workspace.Documents[0].Inspector.Properties.ShowTagInSearchCommand.Execute(tag);

    Assert.Equal(tag.Chip, requested);
  }

  [Fact]
  public async Task DocumentCount_OpenAndClose_CountsTheOpenDocuments()
  {
    await OpenThreeAsync();
    Assert.Equal(3, _workspace.DocumentCount);

    _workspace.Close(_workspace.Documents[0]);

    Assert.Equal(2, _workspace.DocumentCount);
  }

  [Fact]
  public async Task OpenAsync_WithAFindQuery_PassesItToTheDocument()
  {
    List<Guid> sheets = Bundle(10423, 3);
    _apiClient.Setup(c => c.FindInDocumentAsync("harbor", 10423, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new SearchPage(0, 0, 1, []));

    await _workspace.OpenAsync(sheets[0], sheets[1], "harbor");

    Assert.Equal("harbor", Assert.Single(_workspace.Documents).FindText);
    _apiClient.Verify(c => c.FindInDocumentAsync("harbor", 10423, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task OpenAsync_BundleAlreadyOpen_ActivatesItsTabAndGoesToTheSheet()
  {
    List<Guid> first = Bundle(1, 4);
    List<Guid> second = Bundle(2, 2);
    await _workspace.OpenAsync(first[0], first[0]);
    await _workspace.OpenAsync(second[0], second[0]);

    await _workspace.OpenAsync(first[0], first[3]);

    Assert.Equal(2, _workspace.Documents.Count);
    DocumentViewModel document = _workspace.Documents[0];
    Assert.Same(document, _workspace.ActiveDocument);
    Assert.Equal("Page 4 of 4", document.PageLabel);
    _apiClient.Verify(c => c.GetBundleSheetsAsync(first[0], It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task OpenAsync_TwoBundles_EachKeepsItsOwnPageAndCache()
  {
    List<Guid> first = Bundle(1, 3);
    List<Guid> second = Bundle(2, 3);
    await _workspace.OpenAsync(first[0], first[0]);
    await _workspace.OpenAsync(second[0], second[2]);
    DocumentViewModel a = _workspace.Documents[0];
    DocumentViewModel b = _workspace.Documents[1];

    await a.NextCommand.ExecuteAsync(null);

    Assert.Equal("Page 2 of 3", a.PageLabel);
    Assert.Equal(PdfOf(first[1]), a.CurrentPdf);
    Assert.Equal("Page 3 of 3", b.PageLabel);
    Assert.Equal(PdfOf(second[2]), b.CurrentPdf);
    // Each page was fetched once: the two documents don't share or clear each other's cache.
    _apiClient.Verify(c => c.GetPagePdfAsync(first[1], It.IsAny<CancellationToken>()), Times.Once);
    _apiClient.Verify(c => c.GetPagePdfAsync(second[2], It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task Close_ActiveLastDocumentWhileLoading_CancelsItsLoadsAndActivatesTheOneBefore()
  {
    List<Guid> a = Bundle(1, 1);
    List<Guid> b = Bundle(2, 2);
    List<Guid> c = Bundle(3, 1);
    await _workspace.OpenAsync(a[0], a[0]);
    await _workspace.OpenAsync(c[0], c[0]);
    CancellationToken passed = default;
    TaskCompletionSource<byte[]> page = new();
    _apiClient.Setup(x => x.GetPagePdfAsync(b[0], It.IsAny<CancellationToken>()))
      .Callback<Guid, CancellationToken>((_, ct) =>
      {
        passed = ct;
        ct.Register(() => page.TrySetCanceled(ct));
      })
      .Returns(page.Task);
    Task opening = _workspace.OpenAsync(b[0], b[0]);
    DocumentViewModel closing = _workspace.Documents[2];
    _workspace.Activate(_workspace.Documents[1]);
    _workspace.Activate(closing);

    _workspace.Close(closing);
    await opening;

    Assert.True(passed.IsCancellationRequested);
    Assert.Equal(2, _workspace.Documents.Count);
    Assert.DoesNotContain(closing, _workspace.Documents);
    // It was the last one: the one before it becomes active.
    Assert.Same(_workspace.Documents[1], _workspace.ActiveDocument);
  }

  [Fact]
  public async Task Close_ActiveFirstOfThree_ActivatesTheDocumentAfterIt()
  {
    await OpenThreeAsync();
    DocumentViewModel first = _workspace.Documents[0];
    DocumentViewModel second = _workspace.Documents[1];
    _workspace.Activate(first);

    _workspace.Close(first);

    Assert.Same(second, _workspace.ActiveDocument);
  }

  [Fact]
  public async Task Close_InactiveDocument_KeepsTheActiveOne()
  {
    await OpenThreeAsync();
    DocumentViewModel active = _workspace.Documents[2];

    _workspace.Close(_workspace.Documents[0]);

    Assert.Same(active, _workspace.ActiveDocument);
    Assert.Equal(2, _workspace.Documents.Count);
  }

  [Fact]
  public async Task Close_TheLastOpenDocument_ActivatesSearch()
  {
    List<Guid> a = Bundle(1, 1);
    await _workspace.OpenAsync(a[0], a[0]);

    _workspace.Close(_workspace.Documents[0]);

    Assert.Empty(_workspace.Documents);
    Assert.True(_workspace.IsSearchActive);
    Assert.False(_workspace.HasDocuments);
  }

  [Fact]
  public async Task Close_NullOrNotOpen_ChangesNothing()
  {
    await OpenThreeAsync();
    DocumentViewModel active = _workspace.ActiveDocument ?? throw new InvalidOperationException("No active document.");

    _workspace.Close(null);
    _workspace.Close(new DocumentViewModel(_apiClient.Object, Guid.NewGuid()));

    Assert.Equal(3, _workspace.Documents.Count);
    Assert.Same(active, _workspace.ActiveDocument);
  }

  [Fact]
  public async Task CloseActive_SearchActive_ClosesNothing()
  {
    await OpenThreeAsync();
    _workspace.ActivateSearch();

    _workspace.CloseActiveCommand.Execute(null);

    Assert.Equal(3, _workspace.Documents.Count);
    Assert.True(_workspace.IsSearchActive);
  }

  [Fact]
  public async Task CloseActive_DocumentActive_ClosesIt()
  {
    await OpenThreeAsync();
    DocumentViewModel active = _workspace.Documents[2];

    _workspace.CloseActiveCommand.Execute(null);

    Assert.DoesNotContain(active, _workspace.Documents);
    Assert.Same(_workspace.Documents[1], _workspace.ActiveDocument);
  }

  [Fact]
  public async Task CloseAll_ThreeOpen_ClosesEveryDocumentAndActivatesSearch()
  {
    await OpenThreeAsync();
    List<DocumentViewModel> documents = [.. _workspace.Documents];
    _apiClient.Invocations.Clear();

    _workspace.CloseAll();
    foreach (DocumentViewModel document in documents)
    {
      await document.NextCommand.ExecuteAsync(null);
    }

    Assert.Empty(_workspace.Documents);
    Assert.True(_workspace.IsSearchActive);
    // Closed documents fetch nothing more.
    _apiClient.Verify(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task ActivateNext_FromTheLastDocument_WrapsToSearchThenTheFirstDocument()
  {
    await OpenThreeAsync();

    _workspace.ActivateNextCommand.Execute(null);
    Assert.True(_workspace.IsSearchActive);

    _workspace.ActivateNextCommand.Execute(null);
    Assert.Same(_workspace.Documents[0], _workspace.ActiveDocument);

    _workspace.ActivateNextCommand.Execute(null);
    Assert.Same(_workspace.Documents[1], _workspace.ActiveDocument);
  }

  [Fact]
  public async Task ActivatePrevious_FromSearch_WrapsToTheLastDocument()
  {
    await OpenThreeAsync();
    _workspace.ActivateSearch();

    _workspace.ActivatePreviousCommand.Execute(null);
    Assert.Same(_workspace.Documents[2], _workspace.ActiveDocument);

    _workspace.ActivatePreviousCommand.Execute(null);
    Assert.Same(_workspace.Documents[1], _workspace.ActiveDocument);
  }

  [Fact]
  public void ActivateNext_NothingOpen_StaysOnSearch()
  {
    _workspace.ActivateNextCommand.Execute(null);
    _workspace.ActivatePreviousCommand.Execute(null);

    Assert.True(_workspace.IsSearchActive);
  }

  [Fact]
  public async Task ActivateLastDocument_AfterSearchWasShown_GoesBackToTheLastActiveDocument()
  {
    await OpenThreeAsync();
    DocumentViewModel middle = _workspace.Documents[1];
    _workspace.Activate(middle);
    _workspace.ActivateSearch();

    _workspace.ActivateLastDocumentCommand.Execute(null);

    Assert.Same(middle, _workspace.ActiveDocument);
  }

  [Fact]
  public async Task LastActiveDocument_ItWasClosed_IsTheLastOpenedOne()
  {
    await OpenThreeAsync();
    DocumentViewModel middle = _workspace.Documents[1];
    _workspace.Activate(middle);
    _workspace.ActivateSearch();

    _workspace.Close(middle);

    Assert.Same(_workspace.Documents[^1], _workspace.LastActiveDocument);
  }

  [Fact]
  public void ActivateLastDocument_NothingOpen_StaysOnSearch()
  {
    _workspace.ActivateLastDocumentCommand.Execute(null);

    Assert.True(_workspace.IsSearchActive);
  }

  [Fact]
  public async Task Activate_ClosedDocument_ChangesNothing()
  {
    await OpenThreeAsync();
    DocumentViewModel closed = _workspace.Documents[0];
    _workspace.Close(closed);
    DocumentViewModel? active = _workspace.ActiveDocument;

    _workspace.Activate(closed);

    Assert.Same(active, _workspace.ActiveDocument);
  }

  [Fact]
  public void Activate_Null_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => _workspace.Activate(null!)); // null! tests the guard.
  }

  [Fact]
  public void Constructor_NullApiClient_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new DocumentWorkspaceViewModel(null!, TestPreferences.Service())); // null! tests the guard.
  }

  [Fact]
  public void Constructor_NullPreferences_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => new DocumentWorkspaceViewModel(_apiClient.Object, null!)); // null! tests the guard.
  }

  // UI-19: where tabs go.
  [Theory]
  [InlineData(DocumentPlacement.Active)]
  [InlineData(DocumentPlacement.Beside)]
  [InlineData(DocumentPlacement.NewWindow)]
  public async Task OpenAsync_NewBundle_AsksForThePlacementBeforeAddingIt(DocumentPlacement placement)
  {
    List<Guid> sheets = Bundle(10423, 2);
    List<(DocumentPlacement Placement, bool AlreadyAdded)> requests = [];
    _workspace.PlacementRequested += (_, e) => requests.Add((e.Placement, _workspace.Documents.Contains(e.Document)));

    await _workspace.OpenAsync(sheets[0], sheets[0], null, placement);

    Assert.Equal([(placement, false)], requests);
    Assert.Same(Assert.Single(_workspace.Documents), _workspace.ActiveDocument);
  }

  [Fact]
  public async Task OpenAsync_BundleAlreadyOpenBeside_MovesItsTabWithoutOpeningASecond()
  {
    List<Guid> sheets = Bundle(10423, 3);
    await _workspace.OpenAsync(sheets[0], sheets[0]);
    DocumentViewModel document = _workspace.Documents[0];
    List<DocumentPlacementEventArgs> requests = [];
    _workspace.PlacementRequested += (_, e) => requests.Add(e);

    await _workspace.OpenAsync(sheets[0], sheets[2], null, DocumentPlacement.Beside);

    DocumentPlacementEventArgs request = Assert.Single(requests);
    Assert.Same(document, request.Document);
    Assert.Equal(DocumentPlacement.Beside, request.Placement);
    Assert.Same(document, Assert.Single(_workspace.Documents));
    Assert.Equal(2, document.CurrentIndex);
  }

  [Fact]
  public async Task OpenAsync_BundleAlreadyOpenPlainOpen_LeavesItsTabWhereItIs()
  {
    List<Guid> sheets = Bundle(10423, 2);
    await _workspace.OpenAsync(sheets[0], sheets[0]);
    int requests = 0;
    _workspace.PlacementRequested += (_, _) => requests++;

    await _workspace.OpenAsync(sheets[0], sheets[1]);

    Assert.Equal(0, requests);
  }

  [Theory]
  [InlineData(nameof(DocumentWorkspaceViewModel.MoveBesideCommand), DocumentPlacement.Beside)]
  [InlineData(nameof(DocumentWorkspaceViewModel.MoveToMainCommand), DocumentPlacement.Main)]
  [InlineData(nameof(DocumentWorkspaceViewModel.MoveToNewWindowCommand), DocumentPlacement.NewWindow)]
  public async Task MoveCommands_OpenDocument_AskForThePlacementAndActivateIt(string command, DocumentPlacement expected)
  {
    await OpenThreeAsync();
    DocumentViewModel first = _workspace.Documents[0];
    List<DocumentPlacementEventArgs> requests = [];
    _workspace.PlacementRequested += (_, e) => requests.Add(e);

    CommunityToolkit.Mvvm.Input.IRelayCommand<DocumentViewModel?> move = command switch
    {
      nameof(DocumentWorkspaceViewModel.MoveBesideCommand) => _workspace.MoveBesideCommand,
      nameof(DocumentWorkspaceViewModel.MoveToMainCommand) => _workspace.MoveToMainCommand,
      _ => _workspace.MoveToNewWindowCommand,
    };
    move.Execute(first);

    DocumentPlacementEventArgs request = Assert.Single(requests);
    Assert.Same(first, request.Document);
    Assert.Equal(expected, request.Placement);
    Assert.Same(first, _workspace.ActiveDocument);
  }

  [Fact]
  public async Task Place_ClosedOrNullDocument_ChangesNothing()
  {
    await OpenThreeAsync();
    DocumentViewModel closed = _workspace.Documents[0];
    _workspace.Close(closed);
    int requests = 0;
    _workspace.PlacementRequested += (_, _) => requests++;

    _workspace.Place(closed, DocumentPlacement.Beside);
    _workspace.Place(null, DocumentPlacement.Beside);

    Assert.Equal(0, requests);
  }

  [Fact]
  public async Task CloseOthers_ThreeOpen_KeepsOnlyTheGivenDocumentAndActivatesIt()
  {
    await OpenThreeAsync();
    DocumentViewModel middle = _workspace.Documents[1];
    DocumentViewModel first = _workspace.Documents[0];

    _workspace.CloseOthersCommand.Execute(middle);

    Assert.Same(middle, Assert.Single(_workspace.Documents));
    Assert.Same(middle, _workspace.ActiveDocument);
    first.NextCommand.Execute(null);
    Assert.Equal(0, first.CurrentIndex);
  }

  [Fact]
  public async Task CloseOthers_NotOpen_ChangesNothing()
  {
    await OpenThreeAsync();
    DocumentViewModel closed = _workspace.Documents[0];
    _workspace.Close(closed);

    _workspace.CloseOthers(closed);
    _workspace.CloseOthers(null);

    Assert.Equal(2, _workspace.Documents.Count);
  }

  [Fact]
  public async Task ShownDocumentCount_TwoShown_OffersTheLinkToggleOnEveryDocument()
  {
    await OpenThreeAsync();
    DocumentViewModel first = _workspace.Documents[0];
    DocumentViewModel second = _workspace.Documents[1];
    Assert.Equal(0, _workspace.ShownDocumentCount);

    first.IsShown = true;
    Assert.Equal(1, _workspace.ShownDocumentCount);
    Assert.All(_workspace.Documents, d => Assert.False(d.CanLinkPages));

    second.IsShown = true;
    Assert.Equal(2, _workspace.ShownDocumentCount);
    Assert.All(_workspace.Documents, d => Assert.True(d.CanLinkPages));

    _workspace.Close(second);
    Assert.Equal(1, _workspace.ShownDocumentCount);
    Assert.All(_workspace.Documents, d => Assert.False(d.CanLinkPages));
  }

  // UI-19: linked paging.
  [Fact]
  public async Task LinkedPaging_TwoLinkedShown_FlippingOneMovesTheOther()
  {
    (DocumentViewModel left, DocumentViewModel right) = await OpenLinkedPairAsync(5, 5);

    await left.NextCommand.ExecuteAsync(null);
    await left.NextCommand.ExecuteAsync(null);

    Assert.Equal(2, left.CurrentIndex);
    Assert.Equal(2, right.CurrentIndex);

    await right.PreviousCommand.ExecuteAsync(null);

    Assert.Equal(1, left.CurrentIndex);
    Assert.Equal(1, right.CurrentIndex);
  }

  [Fact]
  public async Task LinkedPaging_ThreeLinkedShown_EachOtherMovesOnceByTheSameNumberOfPages()
  {
    List<DocumentViewModel> documents = [];
    foreach (long number in new long[] { 1, 2, 3 })
    {
      List<Guid> sheets = Bundle(number, 8);
      await _workspace.OpenAsync(sheets[0], sheets[0]);
      DocumentViewModel document = _workspace.Documents[^1];
      document.IsShown = true;
      document.IsPageLinked = true;
      documents.Add(document);
    }

    documents[0].PageBoxText = "4";
    await documents[0].GoToPageBoxAsync();

    // A move made by the link isn't passed on again, so nobody moves by 3 twice.
    Assert.All(documents, d => Assert.Equal(3, d.CurrentIndex));
  }

  [Fact]
  public async Task LinkedPaging_OtherIsShorter_ItStopsAtItsLastPageAndComesBackByTheSameNumber()
  {
    (DocumentViewModel longer, DocumentViewModel shorter) = await OpenLinkedPairAsync(6, 2);

    await longer.LastCommand.ExecuteAsync(null);
    Assert.Equal(5, longer.CurrentIndex);
    Assert.Equal(1, shorter.CurrentIndex);

    await longer.PreviousCommand.ExecuteAsync(null);
    Assert.Equal(0, shorter.CurrentIndex);
  }

  [Fact]
  public async Task LinkedPaging_ToggledOffOnOne_NeitherMovesTheOther()
  {
    (DocumentViewModel left, DocumentViewModel right) = await OpenLinkedPairAsync(5, 5);
    right.IsPageLinked = false;

    await left.NextCommand.ExecuteAsync(null);
    await right.NextCommand.ExecuteAsync(null);
    await right.NextCommand.ExecuteAsync(null);

    Assert.Equal(1, left.CurrentIndex);
    Assert.Equal(2, right.CurrentIndex);
  }

  [Fact]
  public async Task LinkedPaging_LinkedDocumentHidden_DoesNotMove()
  {
    (DocumentViewModel left, DocumentViewModel right) = await OpenLinkedPairAsync(5, 5);
    right.IsShown = false;

    await left.NextCommand.ExecuteAsync(null);

    Assert.Equal(0, right.CurrentIndex);
  }

  [Fact]
  public async Task LinkedPaging_LinkedDocumentClosed_OthersStillFlipAlone()
  {
    (DocumentViewModel left, DocumentViewModel right) = await OpenLinkedPairAsync(5, 5);
    _workspace.Close(right);

    await left.NextCommand.ExecuteAsync(null);

    Assert.Equal(1, left.CurrentIndex);
    Assert.Equal(0, right.CurrentIndex);
    Assert.False(left.CanLinkPages);
  }

  [Fact]
  public async Task LinkedPaging_ResultOpenedAgainAtAnotherPage_IsNotPassedOn()
  {
    (DocumentViewModel left, DocumentViewModel right) = await OpenLinkedPairAsync(5, 5);
    BundleSheets sheets = await _apiClient.Object.GetBundleSheetsAsync(left.BundleId, TestContext.Current.CancellationToken);

    await _workspace.OpenAsync(left.BundleId, sheets.Sheets[3].SheetId);

    Assert.Equal(3, left.CurrentIndex);
    Assert.Equal(0, right.CurrentIndex);
  }

  // UI-19: the narrow search's preview in the beside pane.
  [Fact]
  public async Task PreviewAsync_NoBesidePane_DoesNothing()
  {
    List<Guid> sheets = Bundle(10423, 1);

    await _workspace.PreviewAsync(sheets[0], sheets[0]);

    Assert.Empty(_workspace.Documents);
  }

  [Fact]
  public async Task PreviewAsync_BesidePane_OpensItBesideWithoutActivatingIt()
  {
    List<Guid> sheets = Bundle(10423, 2);
    _workspace.HasBesidePane = true;
    List<DocumentPlacementEventArgs> requests = [];
    _workspace.PlacementRequested += (_, e) => requests.Add(e);

    await _workspace.PreviewAsync(sheets[0], sheets[1]);

    DocumentViewModel document = Assert.Single(_workspace.Documents);
    DocumentPlacementEventArgs request = Assert.Single(requests);
    Assert.Equal(DocumentPlacement.Beside, request.Placement);
    Assert.False(request.Activate);
    Assert.True(_workspace.IsSearchActive);
    Assert.Same(document, _workspace.PreviewDocument);
    Assert.Equal(1, document.CurrentIndex);
  }

  [Fact]
  public async Task PreviewAsync_AnotherResult_ReplacesTheUnusedPreview()
  {
    List<Guid> first = Bundle(10423, 1);
    List<Guid> second = Bundle(10431, 1);
    _workspace.HasBesidePane = true;
    await _workspace.PreviewAsync(first[0], first[0]);
    DocumentViewModel previewed = _workspace.Documents[0];

    await _workspace.PreviewAsync(second[0], second[0]);

    DocumentViewModel document = Assert.Single(_workspace.Documents);
    Assert.Equal(second[0], document.BundleId);
    Assert.Same(document, _workspace.PreviewDocument);
    Assert.DoesNotContain(previewed, _workspace.Documents);
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public async Task PreviewAsync_PreviewUsedSince_KeepsItOpen(bool activated)
  {
    List<Guid> first = Bundle(10423, 1);
    List<Guid> second = Bundle(10431, 1);
    _workspace.HasBesidePane = true;
    await _workspace.PreviewAsync(first[0], first[0]);
    DocumentViewModel previewed = _workspace.Documents[0];
    if (activated)
    {
      _workspace.Activate(previewed);
      _workspace.ActivateSearch();
    }
    else
    {
      await _workspace.OpenAsync(first[0], first[0], null, DocumentPlacement.Beside);
    }

    await _workspace.PreviewAsync(second[0], second[0]);

    Assert.Equal(2, _workspace.Documents.Count);
    Assert.Contains(previewed, _workspace.Documents);
  }

  [Fact]
  public async Task PreviewAsync_BundleAlreadyOpen_MovesItBesideWithoutActivatingOrClosingIt()
  {
    List<Guid> sheets = Bundle(10423, 3);
    await _workspace.OpenAsync(sheets[0], sheets[0]);
    _workspace.ActivateSearch();
    _workspace.HasBesidePane = true;
    List<DocumentPlacementEventArgs> requests = [];
    _workspace.PlacementRequested += (_, e) => requests.Add(e);

    await _workspace.PreviewAsync(sheets[0], sheets[2]);

    DocumentPlacementEventArgs request = Assert.Single(requests);
    Assert.False(request.Activate);
    Assert.True(_workspace.IsSearchActive);
    Assert.Null(_workspace.PreviewDocument);
    Assert.Equal(2, Assert.Single(_workspace.Documents).CurrentIndex);
  }

  private async Task<(DocumentViewModel First, DocumentViewModel Second)> OpenLinkedPairAsync(int firstPages, int secondPages)
  {
    List<Guid> first = Bundle(10423, firstPages);
    List<Guid> second = Bundle(10431, secondPages);
    await _workspace.OpenAsync(first[0], first[0]);
    await _workspace.OpenAsync(second[0], second[0]);
    foreach (DocumentViewModel document in _workspace.Documents)
    {
      document.IsShown = true;
      document.IsPageLinked = true;
    }

    return (_workspace.Documents[0], _workspace.Documents[1]);
  }

  private static byte[] PdfOf(Guid sheetId) => sheetId.ToByteArray()[..4];

  private async Task OpenThreeAsync()
  {
    foreach (long number in new long[] { 1, 2, 3 })
    {
      List<Guid> sheets = Bundle(number, 1);
      await _workspace.OpenAsync(sheets[0], sheets[0]);
    }
  }

  // UI-38: pins are shared by the open documents; open or closed is each document's own.
  [Fact]
  public async Task DetailsPanel_ToggledInOneDocument_OpensOnlyThere()
  {
    await OpenThreeAsync();

    _workspace.Documents[2].DetailsPanel.Toggle();

    Assert.Equal([false, false, true], _workspace.Documents.Select(d => d.DetailsPanel.IsFlyout));
  }

  [Fact]
  public async Task DetailsPanel_PinnedInOneDocument_DocksInEveryDocumentAndTheNextOne()
  {
    await OpenThreeAsync();

    _workspace.Documents[1].DetailsPanel.TogglePin();

    Assert.All(_workspace.Documents, d => Assert.True(d.DetailsPanel.IsDocked));
    List<Guid> fourth = Bundle(4, 1);
    await _workspace.OpenAsync(fourth[0], fourth[0]);
    Assert.True(_workspace.Documents[3].DetailsPanel.IsDocked);
  }

  [Fact]
  public async Task DetailsPanel_Unpinned_StaysOpenAsAFlyoutThereAndClosesInTheOthers()
  {
    await OpenThreeAsync();
    _workspace.Documents[0].DetailsPanel.TogglePin();

    _workspace.Documents[2].DetailsPanel.TogglePin();

    Assert.True(_workspace.Documents[2].DetailsPanel.IsFlyout);
    Assert.All(_workspace.Documents.Take(2), d => Assert.False(d.DetailsPanel.IsOpen));
    Assert.All(_workspace.Documents, d => Assert.False(d.DetailsPanel.IsPinned));
    List<Guid> fourth = Bundle(4, 1);
    await _workspace.OpenAsync(fourth[0], fourth[0]);
    Assert.False(_workspace.Documents[3].DetailsPanel.IsOpen);
  }

  [Fact]
  public async Task PagesPanel_UnpinnedInOneDocument_ClosesInTheOthersAndInLaterOnes()
  {
    await OpenThreeAsync();
    Assert.All(_workspace.Documents, d => Assert.True(d.PagesPanel.IsDocked));

    _workspace.Documents[2].PagesPanel.TogglePin();

    Assert.Equal([false, false, true], _workspace.Documents.Select(d => d.PagesPanel.IsFlyout));
    List<Guid> fourth = Bundle(4, 1);
    await _workspace.OpenAsync(fourth[0], fourth[0]);
    Assert.False(_workspace.Documents[3].PagesPanel.IsOpen);
  }

  [Fact]
  public async Task DockedPanel_HiddenInOneDocument_StaysPinnedAndOpenInTheOthers()
  {
    await OpenThreeAsync();

    _workspace.Documents[0].PagesPanel.Toggle();

    Assert.Equal([false, true, true], _workspace.Documents.Select(d => d.PagesPanel.IsDocked));
    Assert.All(_workspace.Documents, d => Assert.True(d.PagesPanel.IsPinned));
    Assert.True(_preferences.Current.PageStripPinned);
  }

  [Fact]
  public async Task DismissFlyouts_FlyoutsInTwoDocuments_ClosesBothAndLeavesDockedPanels()
  {
    await OpenThreeAsync();
    _workspace.Documents[0].DetailsPanel.Toggle();
    _workspace.Documents[1].DetailsPanel.Toggle();

    _workspace.DismissFlyouts();

    Assert.All(_workspace.Documents, d => Assert.False(d.DetailsPanel.IsOpen));
    Assert.All(_workspace.Documents, d => Assert.True(d.PagesPanel.IsDocked));
  }

  [Fact]
  public async Task ReportPagePressed_FlyoutOpen_ClosesItAndRaisesPagePressed()
  {
    await OpenThreeAsync();
    _workspace.Documents[2].DetailsPanel.Toggle();
    int raised = 0;
    _workspace.PagePressed += (_, _) => raised++;

    _workspace.ReportPagePressed();

    Assert.False(_workspace.Documents[2].DetailsPanel.IsOpen);
    Assert.Equal(1, raised);
  }

  [Fact]
  public async Task CloseFlyouts_CalledTwice_ReportsWhetherOneWasClosed()
  {
    await OpenThreeAsync();
    _workspace.Documents[1].DetailsPanel.Toggle();

    Assert.True(_workspace.CloseFlyouts());
    Assert.False(_workspace.CloseFlyouts());
  }

  [Fact]
  public async Task Activate_AnotherDocument_ClosesTheLeftDocumentsFlyout()
  {
    await OpenThreeAsync();
    DocumentViewModel left = _workspace.Documents[2];
    left.DetailsPanel.Toggle();

    _workspace.Activate(_workspace.Documents[0]);

    Assert.False(left.DetailsPanel.IsOpen);
    Assert.True(left.PagesPanel.IsDocked);
  }

  [Fact]
  public async Task ActivateSearch_FlyoutOpen_ClosesIt()
  {
    await OpenThreeAsync();
    _workspace.Documents[2].DetailsPanel.Toggle();

    _workspace.ActivateSearch();

    Assert.False(_workspace.Documents[2].DetailsPanel.IsOpen);
  }

  // The edit exceptions: a click elsewhere leaves Details open while the title is being edited.
  [Fact]
  public async Task DismissFlyouts_TitleBeingEdited_LeavesDetailsOpenUntilTheEditEnds()
  {
    List<Guid> sheets = Bundle(1, 1);
    _apiClient.Setup(c => c.GetBundleDetailsAsync(sheets[0], It.IsAny<CancellationToken>())).ReturnsAsync(
      new BundleDetails(sheets[0], 1, "Lease", "Lease", DateTimeOffset.UnixEpoch, BundleDetails.CreatedByYou, 1, [], new PageTextCounts(1, 0, 0), new AccessSummary(1, 0, 0, 0), Title: "Lease", CanEdit: true));
    await _workspace.OpenAsync(sheets[0], sheets[0]);
    DocumentViewModel document = _workspace.Documents[0];
    document.DetailsPanel.Toggle();
    await document.Inspector.Properties.StartEditTitleCommand.ExecuteAsync(null);
    Assert.True(document.Inspector.Properties.IsEditingTitle);

    _workspace.ReportPagePressed();
    Assert.True(document.DetailsPanel.IsFlyout);

    document.Inspector.Properties.CancelTitleCommand.Execute(null);
    _workspace.ReportPagePressed();
    Assert.False(document.DetailsPanel.IsOpen);
  }

  // PREF-1: the default zoom and the remembered inspector.
  [Theory]
  [InlineData(ViewerZoom.FitWidth)]
  [InlineData(ViewerZoom.FitPage)]
  [InlineData(ViewerZoom.ActualSize)]
  public async Task OpenAsync_DefaultZoom_NewDocumentStartsAtIt(ViewerZoom zoom)
  {
    _preferences.Update(p => p with { DefaultZoom = zoom });
    List<Guid> sheets = Bundle(1, 1);

    await _workspace.OpenAsync(sheets[0], sheets[0]);

    Assert.Same(ZoomOption.For(zoom), Assert.Single(_workspace.Documents).Zoom);
  }

  [Fact]
  public async Task DefaultZoom_ChangedWhileADocumentIsOpen_TheOpenDocumentKeepsItsZoom()
  {
    List<Guid> first = Bundle(1, 1);
    await _workspace.OpenAsync(first[0], first[0]);

    _preferences.Update(p => p with { DefaultZoom = ViewerZoom.FitPage });
    List<Guid> second = Bundle(2, 1);
    await _workspace.OpenAsync(second[0], second[0]);

    Assert.Same(ZoomOption.FitWidth, _workspace.Documents[0].Zoom);
    Assert.Same(ZoomOption.FitPage, _workspace.Documents[1].Zoom);
  }

  [Theory]
  [InlineData(true, false)]
  [InlineData(false, true)]
  [InlineData(true, true)]
  [InlineData(false, false)]
  public async Task OpenAsync_SavedPins_DocumentStartsFromThemAndTheyAreNotSavedAgain(bool details, bool pages)
  {
    Mock<ILocalPreferencesStore> store = TestPreferences.Mock(new LocalPreferences(InspectorPinned: details, PageStripPinned: pages));
    LocalPreferencesService preferences = new(store.Object);
    DocumentWorkspaceViewModel workspace = new(_apiClient.Object, preferences);
    List<Guid> sheets = Bundle(1, 1);

    await workspace.OpenAsync(sheets[0], sheets[0]);
    await preferences.PendingSave;

    DocumentViewModel document = Assert.Single(workspace.Documents);
    Assert.Equal(details, document.DetailsPanel.IsDocked);
    Assert.Equal(details, document.DetailsPanel.IsOpen);
    Assert.Equal(pages, document.PagesPanel.IsDocked);
    Assert.Equal(pages, document.PagesPanel.IsOpen);
    store.Verify(s => s.SaveAsync(It.IsAny<LocalPreferences>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task DetailsPanel_PinnedInADocument_IsSavedOnce()
  {
    await OpenThreeAsync();

    _workspace.Documents[0].DetailsPanel.TogglePin();
    await _preferences.PendingSave;

    LocalPreferences saved = new(InspectorPinned: true);
    Assert.Equal(saved, _preferences.Current);
    _store.Verify(s => s.SaveAsync(It.IsAny<LocalPreferences>(), It.IsAny<CancellationToken>()), Times.Once);
    _store.Verify(s => s.SaveAsync(saved, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task PagesPanel_UnpinnedInADocument_IsSaved()
  {
    await OpenThreeAsync();

    _workspace.Documents[0].PagesPanel.TogglePin();
    await _preferences.PendingSave;

    LocalPreferences saved = new(PageStripPinned: false);
    _store.Verify(s => s.SaveAsync(saved, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task PinsChangedByTheService_Reset_ClosesDetailsAndDocksPagesInEveryDocument()
  {
    await OpenThreeAsync();
    _workspace.Documents[0].DetailsPanel.TogglePin();
    _workspace.Documents[0].PagesPanel.TogglePin();

    _preferences.Update(_ => LocalPreferences.Default);

    Assert.All(_workspace.Documents, d => Assert.False(d.DetailsPanel.IsPinned || d.DetailsPanel.IsOpen));
    Assert.All(_workspace.Documents, d => Assert.True(d.PagesPanel.IsDocked));
  }

  // A bundle whose first sheet's id is the bundle's id.
  private List<Guid> Bundle(long documentNumber, int count)
  {
    List<Guid> sheets = [.. Enumerable.Range(0, count).Select(_ => Guid.NewGuid())];
    _apiClient.Setup(c => c.GetBundleSheetsAsync(sheets[0], It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(sheets[0], documentNumber, sheets.Select((id, i) => new BundleSheet(id, i + 1)).ToList()));
    return sheets;
  }
}