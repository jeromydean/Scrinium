using Moq;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

public sealed class DocumentWorkspaceViewModelTests
{
  private readonly Mock<IScriniumApiClient> _apiClient = new();
  private readonly DocumentWorkspaceViewModel _workspace;

  public DocumentWorkspaceViewModelTests()
  {
    _apiClient.Setup(c => c.GetPagePdfAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid id, CancellationToken _) => PdfOf(id));
    _apiClient.Setup(c => c.GetThumbnailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync([1]);
    _workspace = new DocumentWorkspaceViewModel(_apiClient.Object);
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
    Assert.Throws<ArgumentNullException>(() => new DocumentWorkspaceViewModel(null!)); // null! tests the guard.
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

  // A bundle whose first sheet's id is the bundle's id.
  private List<Guid> Bundle(long documentNumber, int count)
  {
    List<Guid> sheets = [.. Enumerable.Range(0, count).Select(_ => Guid.NewGuid())];
    _apiClient.Setup(c => c.GetBundleSheetsAsync(sheets[0], It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleSheets(sheets[0], documentNumber, sheets.Select((id, i) => new BundleSheet(id, i + 1)).ToList()));
    return sheets;
  }
}