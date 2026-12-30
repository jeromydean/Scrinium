using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.ViewModels;
using Scrinium.Core.Ingestion;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// SEARCH-19: two fresh uploads share words no other document has. Previewing the first and clicking the Similar tab
/// lists the second first (more_like_this on the page text through the real API, Worker and OpenSearch), never the
/// first itself; a click on the row opens the second in a document tab.
/// </summary>
public sealed class SimilarCheck : ILiveCheck
{
  public string Name => "similar";

  public string Description => "the preview's Similar tab lists a fresh upload's twin first, never itself, and opens it; similar screenshot";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    string pairId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    LiveUpload first = await UploadAsync(session, pairId, ct);
    LiveUpload twin = await UploadAsync(session, pairId, ct);

    SearchViewModel search = session.ViewModel.Search;
    await session.SearchForAsync(first, ct);
    search.SelectedResult = search.Results.First(r => r.BundleId == first.BundleId);
    await session.WaitForAsync(() => search.Preview.IsOpen && !search.Preview.IsLoading, "the preview to open", ct);

    session.Click(session.Find<Button>("PreviewTabSimilar"));
    await session.WaitForAsync(() => !search.Preview.IsSimilarLoading && (search.Preview.Similar.Count > 0 || search.Preview.SimilarNote.Length > 0 || search.Preview.HasSimilarError), "the similar documents", ct);
    session.Note("Similar: " + string.Join(" | ", search.Preview.Similar.Select(s => s.Title)));
    LiveSession.Expect(!search.Preview.HasSimilarError, $"The similar documents loaded (error: {search.Preview.SimilarError}).");
    LiveSession.Expect(search.Preview.Similar.Count > 0 && search.Preview.Similar[0].BundleId == twin.BundleId, "The twin upload is the most similar document.");
    LiveSession.Expect(search.Preview.Similar.All(s => s.BundleId != first.BundleId), "The previewed document is not among its similar documents.");
    LiveSession.Expect(session.Find<Control>("PreviewSimilarPanel").IsEffectivelyVisible, "The Similar panel is shown.");
    LiveSession.Expect(!session.Find<Control>("PreviewPagePanel").IsEffectivelyVisible, "The sheet is hidden while Similar is shown.");
    session.SaveScreenshot("similar");

    Dispatcher.UIThread.RunJobs();
    Button row = session.Find<Control>("PreviewSimilarList").GetVisualDescendants().OfType<Button>().FirstOrDefault()
      ?? throw new LiveCheckFailedException("The first similar document has no row.");
    session.Click(row);
    await session.WaitForAsync(() => session.ViewModel.Documents.ActiveDocument is { BundleId: var id, IsLoading: false } && id == twin.BundleId, "the twin to open in a document tab", ct);
  }

  // Three pages whose words only this check's two uploads share: the pair id behind prefixes, so each is a word of its
  // own. Each upload has its own run id, which LiveUpload searches for to know it is indexed.
  private static Task<LiveUpload> UploadAsync(LiveSession session, string pairId, CancellationToken ct)
  {
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string[] words = ["harbor", "ledger", "tenancy", "wharf", "manifest", "cargo"];
    IReadOnlyList<IReadOnlyList<string>> pages = Enumerable.Range(1, 3)
      .Select(page => (IReadOnlyList<string>)
      [
        string.Format(CultureInfo.InvariantCulture, "Scrinium UI live check {0}", runId),
        string.Join(' ', words.Select(w => w + pairId)),
        string.Format(CultureInfo.InvariantCulture, "Synthetic similar sheet {0}", page),
      ])
      .ToList();
    return LiveUpload.CreateAsync(
      session.ApiClient,
      runId,
      LiveUpload.FileNameFor(runId),
      Ingestion.Rendering.SyntheticPdf.CreateDocument(pages),
      ContentTypes.Pdf,
      TimeProvider.System,
      ct);
  }
}