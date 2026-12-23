using System.Globalization;
using System.Net;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// SEC-1: the inspector's access list against the running stack. The window's user uploads a document
/// (and so holds Manage on it), removes the default upload group in the Access tab, and a second dev
/// user (the witness, also in that group) loses the document: it leaves their search and its details and
/// page answer 404. Then the window's user adds the witness with Read through the picker, and the witness
/// finds the document again.
/// </summary>
public sealed class AccessCheck : ILiveCheck
{
  // The Worker re-indexes the bundle after an access change through the outbox.
  private static readonly TimeSpan IndexWait = TimeSpan.FromSeconds(30);

  public string Name => "access";

  public string Description => "removing the upload group hides the document from a second user; adding them with Read shows it again";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveWitness witness = session.Witness
      ?? throw new LiveCheckFailedException($"No second user: run docker/ui-live-check.ps1, which sets {LiveCheckOptions.WitnessTokenVariable}.");
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    LiveUpload upload = await LiveUpload.CreateAsync(session.ApiClient, runId, TimeProvider.System, ct);
    BundleSheets sheets = await session.ApiClient.GetBundleSheetsAsync(upload.BundleId, ct);
    Guid firstSheet = sheets.Sheets[0].SheetId;
    session.Note($"Witness: {witness.UserName}; document {upload.DocumentNumber}.");

    await PollAsync(() => WitnessFindsAsync(witness, upload, ct), true, "the witness to find the document through the upload group", ct);

    await session.OpenAsync(upload, ct);
    DocumentViewModel document = session.ActiveDocument;
    await session.WaitForAsync(() => document.Inspector.Details is not null, "the document's facts", ct);
    LiveSession.Expect(document.Inspector.CanManageAccess, "The uploader may manage the document's access.");
    session.Click(session.Find<ToggleButton>("DetailsPanelButton"));
    await session.WaitForAsync(() => session.Find<Control>("Inspector").IsEffectivelyVisible, "the inspector to open", ct);
    session.Click(session.Find<Button>("InspectorTabAccess"));
    AccessListViewModel list = document.Inspector.AccessList;
    await session.WaitForAsync(() => list.IsLoaded && !list.IsBusy, "the access list", ct);
    LiveSession.Expect(session.Find<Control>("AccessListSection").IsEffectivelyVisible, "The Access tab shows the access list.");

    int ownerIndex = IndexOf(list, e => e.Entry.Kind == BundleAccessEntry.UserKind && e.Level == AccessLevels.Manage);
    int groupIndex = IndexOf(list, e => e.Entry.Kind == BundleAccessEntry.GroupKind && e.Entry.Source == BundleAccessEntry.UploadDefaultSource);
    session.Note("Entries: " + string.Join("; ", list.Entries.Select(e => $"{e.DisplayName} ({e.KindText}, {e.Level}, {e.SourceText})")));
    LiveSession.Expect(!RemoveButton(session, ownerIndex).IsEffectivelyEnabled, "The uploader's Manage entry, the only one, can't be removed.");
    session.SaveScreenshot("access-before");

    session.Click(RemoveButton(session, groupIndex));
    await session.WaitForAsync(() => !list.IsBusy && list.Entries.All(e => e.Entry.Kind != BundleAccessEntry.GroupKind), "the group to leave the list", ct);
    LiveSession.Expect(list.Error is null, "Removing the group saved without an error.");
    BundleAccess stored = await session.ApiClient.GetBundleAccessAsync(upload.BundleId, ct);
    LiveSession.Expect(stored.Entries.All(e => e.Kind != BundleAccessEntry.GroupKind), "The server's list has no group left.");

    await PollAsync(() => WitnessFindsAsync(witness, upload, ct), false, "the document to leave the witness's search", ct);
    LiveSession.Expect(await StatusOfAsync(() => witness.ApiClient.GetBundleDetailsAsync(upload.BundleId, ct)) == HttpStatusCode.NotFound, "The document's details answer the witness 404.");
    LiveSession.Expect(await StatusOfAsync(() => witness.ApiClient.GetPagePdfAsync(firstSheet, ct)) == HttpStatusCode.NotFound, "The document's first page answers the witness 404.");

    session.Click(session.Find<TextBox>("AccessSearchBox"));
    session.TypeText(witness.UserName);
    session.PressKey(Key.Enter, PhysicalKey.Enter);
    await session.WaitForAsync(() => !list.IsBusy && list.SearchResults.Any(r => r.Kind == BundleAccessEntry.UserKind), "the picker to find the witness", ct);
    int resultIndex = list.SearchResults.Select((r, i) => (r, i)).First(p => p.r.Kind == BundleAccessEntry.UserKind).i;
    session.Note("Picker found: " + string.Join("; ", list.SearchResults.Select(r => $"{r.DisplayName} ({r.Kind})")));
    session.Click(AddButton(session, resultIndex));
    await session.WaitForAsync(() => !list.IsBusy && list.Entries.Count == 2, "the witness to join the list", ct);
    LiveSession.Expect(list.Error is null, "Adding the witness saved without an error.");
    AccessEntryItem added = list.Entries.Single(e => e.Entry.Kind == BundleAccessEntry.UserKind && e.Level != AccessLevels.Manage);
    LiveSession.Expect(added.Level == AccessLevels.Read && added.SourceText.Length == 0, $"The witness was added with Read, set by a person (got {added.Level}, '{added.SourceText}').");
    string sentence = session.Find<TextBlock>("AccessSentenceText").Text ?? string.Empty;
    LiveSession.Expect(sentence == "Shared with 2 people", $"The summary follows the change: 'Shared with 2 people' (got '{sentence}').");
    session.SaveScreenshot("access-after");

    await PollAsync(() => WitnessFindsAsync(witness, upload, ct), true, "the witness to find the document again", ct);
    BundleDetails details = await witness.ApiClient.GetBundleDetailsAsync(upload.BundleId, ct);
    LiveSession.Expect(details.DocumentNumber == upload.DocumentNumber, "The document's details answer the witness again.");
  }

  private static int IndexOf(AccessListViewModel list, Func<AccessEntryItem, bool> match)
  {
    for (int i = 0; i < list.Entries.Count; i++)
    {
      if (match(list.Entries[i]))
      {
        return i;
      }
    }

    throw new LiveCheckFailedException("The access list lacks an expected entry.");
  }

  private static Button RemoveButton(LiveSession session, int index) => ButtonIn(session, "AccessEntriesList", "AccessEntryRemoveButton", index);

  private static Button AddButton(LiveSession session, int index) => ButtonIn(session, "AccessSearchResultsList", "AccessAddButton", index);

  private static Button ButtonIn(LiveSession session, string listName, string buttonName, int index)
  {
    ItemsControl items = session.Find<ItemsControl>(listName);
    items.ScrollIntoView(index);
    Dispatcher.UIThread.RunJobs();
    Control container = items.ContainerFromIndex(index) ?? throw new LiveCheckFailedException($"Row {index + 1} of {listName} is not shown.");
    return container.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == buttonName)
      ?? throw new LiveCheckFailedException($"Row {index + 1} of {listName} has no {buttonName}.");
  }

  private static async Task<bool> WitnessFindsAsync(LiveWitness witness, LiveUpload upload, CancellationToken ct)
  {
    SearchPage page = await witness.ApiClient.SearchAsync(upload.RunId, SearchFilters.None, SearchSort.Relevance, 0, 5, ct);
    return page.Hits.Any(h => h.BundleId == upload.BundleId);
  }

  // Waits (on the UI thread, letting it run) until the condition returns the wanted value.
  private static async Task PollAsync(Func<Task<bool>> condition, bool wanted, string what, CancellationToken ct)
  {
    DateTimeOffset deadline = DateTimeOffset.UtcNow + IndexWait;
    while (await condition() != wanted)
    {
      if (DateTimeOffset.UtcNow > deadline)
      {
        throw new LiveCheckFailedException($"Timed out waiting for {what}.");
      }

      Dispatcher.UIThread.RunJobs();
      await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
    }
  }

  private static async Task<HttpStatusCode?> StatusOfAsync(Func<Task> call)
  {
    try
    {
      await call();
      return HttpStatusCode.OK;
    }
    catch (ScriniumApiException ex)
    {
      return ex.StatusCode;
    }
  }
}