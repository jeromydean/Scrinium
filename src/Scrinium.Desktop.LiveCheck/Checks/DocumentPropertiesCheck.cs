using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// POC-5: document properties against the running stack. A second window signed in as the dev admin (a Records
/// manager) creates a tag and a document type in Settings, uploads two documents with them chosen in the upload strip
/// and a third with the strip cleared, then sets the third one's title, type and tag in the inspector ("Saved · Undo",
/// Undo of the title), creates a second tag from "+ Add", finds the document by a title word, filters by the tag chip
/// (all three) and by "No type" (none), removes the tag from all three with bulk Tag and undoes it, and meets the
/// conflict notice when a second writer changed the title meanwhile. The window's user (Read through the default group)
/// sees the pencil and "+ Add" disabled with the reason, bulk Tag reports the document as couldn't be changed, and has
/// no Admin. The run's tags and type are archived at the end.
/// </summary>
public sealed class DocumentPropertiesCheck : ILiveCheck
{
  private static readonly TimeSpan Timeout = LiveUpload.ProcessingTimeout + LiveUpload.IndexTimeout;

  public string Name => "document-properties";

  public string Description => "Records manager creates a tag and a type, uploads with them, edits title, type and tags in the inspector, searches, filters, bulk-tags and meets a conflict; a reader can't change anything";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveWitness witness = session.Witness
      ?? throw new LiveCheckFailedException($"No second user: run docker/ui-live-check.ps1, which sets {LiveCheckOptions.WitnessTokenVariable}.");
    await session.WaitForAsync(() => session.ViewModel.Profile is not null, "the user's profile", ct);
    LiveSession.Expect(!session.ViewModel.CanManageMetadata, "The window's user isn't a Records manager (run the check as 'user', the default).");

    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    Names names = new(
      "live-" + runId[..12],
      "live-created-" + runId[..12],
      "Live type " + runId[..12],
      "propertytitle" + runId,
      "Other title " + runId[..12]);
    List<(MetadataListKind Kind, Guid Id)> created = [];

    MainWindowViewModel adminViewModel = witness.ViewModel;
    MainWindow adminWindow = new() { DataContext = adminViewModel, Width = 1440, Height = 900 };
    // WebView2 can't run headless (as in the main window).
    adminWindow.PageWebViewFactory = () => null;
    adminWindow.Show();
    try
    {
      await adminViewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();
      LiveSession.Expect(adminViewModel.IsSignedIn, "The admin window signed in: " + adminViewModel.SignInError);
      LiveSession admin = session.For(adminWindow, adminViewModel, witness.ApiClient, session.Upload);
      await admin.WaitForAsync(() => adminViewModel.CanManageMetadata, "the admin's profile with metadata.manage (the Records manager role)", ct);

      admin.Note("Step: Settings: a tag and a type.");
      await CreateListEntriesAsync(admin, names, created, ct);
      admin.Note("Step: Upload strip: three uploads.");
      IReadOnlyList<LiveUpload> uploads = await UploadThreeAsync(admin, runId, names, ct);
      LiveUpload third = uploads[2];
      admin.Note("Step: Inspector: title, type, tags.");
      await EditInTheInspectorAsync(admin, third, names, created, ct);
      admin.Note("Step: Search and filters.");
      await SearchAndFilterAsync(admin, names, uploads, ct);
      admin.Note("Step: Bulk Tag and Undo.");
      await BulkUntagAndUndoAsync(admin, names, uploads, ct);
      admin.Note("Step: Conflict.");
      await ConflictAsync(admin, third, names, ct);
      admin.Note("Step: Tags page: the creator.");
      await CreatorOnTheTagsPageAsync(admin, names, witness.UserName, ct);
      admin.Note("Step: Reader.");
      await ReaderAsync(session, third, names, ct);
    }
    finally
    {
      // Repeated runs mustn't fill the pickers.
      foreach ((MetadataListKind kind, Guid id) in created)
      {
        try
        {
          await witness.ApiClient.ArchiveAdminListEntryAsync(kind, id, ct);
        }
        catch (ScriniumApiException ex)
        {
          session.Note($"Couldn't archive {kind} {id}: {ex.Message}");
        }
      }

      adminViewModel.Settings.IsShown = false;
      adminWindow.Close();
    }
  }

  // Settings → Tags and Document types: New, a name, Save.
  private static async Task CreateListEntriesAsync(LiveSession admin, Names names, List<(MetadataListKind, Guid)> created, CancellationToken ct)
  {
    SettingsViewModel settings = admin.ViewModel.Settings;
    admin.Click(admin.Find<Button>("RailSettings"));
    LiveSession.Expect(admin.Find<Button>("NavTags").IsEffectivelyEnabled, "Settings → Tags is enabled for a Records manager.");
    admin.Click(admin.Find<Button>("NavTags"));
    await admin.WaitForAsync(() => settings.IsTagsSelected && !settings.Tags.IsLoading && settings.Tags.Error is null, "the Tags page to load", ct);

    admin.Click(admin.Find<Button>("NewTagButton"));
    admin.Click(admin.Find<TextBox>("TagNameBox"));
    admin.TypeText(names.Tag);
    admin.Click(admin.Find<Button>("TagSaveButton"));
    await admin.WaitForAsync(() => !settings.Tags.IsEditorOpen && settings.Tags.Rows.Any(r => r.Name == names.Tag), "the new tag in the list: " + settings.Tags.EditorError, ct);
    MetadataListRow tagRow = settings.Tags.Rows.Single(r => r.Name == names.Tag);
    created.Add((MetadataListKind.Tags, tagRow.Entry.Id));
    LiveSession.Expect(tagRow.DocumentsText == "0 documents", $"The new tag is on no document ({tagRow.DocumentsText}).");
    admin.Click(Row(admin, "TagRows", "TagRow", names.Tag));
    admin.SaveScreenshot("properties-settings-tags");
    admin.Click(admin.Find<Button>("TagCancelButton"));

    admin.Click(admin.Find<Button>("NavDocumentTypes"));
    await admin.WaitForAsync(() => settings.IsDocumentTypesSelected && !settings.DocumentTypes.IsLoading, "the Document types page to load", ct);
    admin.Click(admin.Find<Button>("NewDocumentTypeButton"));
    admin.Click(admin.Find<TextBox>("TypeNameBox"));
    admin.TypeText(names.Type);
    admin.Click(admin.Find<Button>("TypeSaveButton"));
    await admin.WaitForAsync(() => !settings.DocumentTypes.IsEditorOpen && settings.DocumentTypes.Rows.Any(r => r.Name == names.Type), "the new type in the list: " + settings.DocumentTypes.EditorError, ct);
    created.Add((MetadataListKind.DocumentTypes, settings.DocumentTypes.Rows.Single(r => r.Name == names.Type).Entry.Id));
    admin.SaveScreenshot("properties-settings-document-types");

    MetadataLists lists = admin.ViewModel.Search.Lists;
    LiveSession.Expect(lists.ActiveTags.Any(t => t.Name == names.Tag) && lists.ActiveDocumentTypes.Any(t => t.Name == names.Type), "The pickers' lists have the new tag and type at once.");
  }

  // The Processing screen's strip: two uploads with the type and tag, then one with the strip cleared.
  private static async Task<IReadOnlyList<LiveUpload>> UploadThreeAsync(LiveSession admin, string runId, Names names, CancellationToken ct)
  {
    admin.Click(admin.Find<Button>("RailProcessing"));
    admin.Click(admin.Find<Button>("UploadTypeButton"));
    await admin.WaitForAsync(() => admin.InPopup<Button>("UploadTypePopup").Any(b => Equals(b.Content, names.Type)), "the strip's type list", ct);
    LiveSession.ClickInPopup(admin.InPopup<Button>("UploadTypePopup").First(b => Equals(b.Content, names.Type)));
    admin.Click(admin.Find<Button>("UploadAddTagButton"));
    await admin.WaitForAsync(() => admin.InPopup<Button>("UploadTagPopup").Any(b => Equals(b.Content, names.Tag)), "the strip's tag list", ct);
    LiveSession.ClickInPopup(admin.InPopup<Button>("UploadTagPopup").First(b => Equals(b.Content, names.Tag)));
    string given = names.Type + " · " + names.Tag;
    LiveSession.Expect(admin.Find<TextBlock>("DropZoneChoiceText").Text == "Uploads get: " + given, $"The drop zone says what uploads get ({admin.Find<TextBlock>("DropZoneChoiceText").Text}).");

    string[] runIds = [runId[..16] + "a", runId[..16] + "b", runId[..16] + "c"];
    await admin.ViewModel.Upload.UploadFilesCommand.ExecuteAsync(new IUploadSource[]
    {
      new LiveUploadSource(LiveUpload.FileNameFor(runIds[0]), LiveUpload.SyntheticPdf(runIds[0])),
      new LiveUploadSource(LiveUpload.FileNameFor(runIds[1]), LiveUpload.SyntheticPdf(runIds[1])),
    });
    List<UploadRowViewModel> rows = [await SearchableRowAsync(admin, runIds[0], ct), await SearchableRowAsync(admin, runIds[1], ct)];
    LiveSession.Expect(rows.All(r => r.HasGiven && r.Given?.Text == given), "Both upload rows show the type and tag they got.");
    admin.SaveScreenshot("properties-upload-strip");

    admin.Click(admin.Find<Button>("UploadChoiceClear"));
    LiveSession.Expect(!admin.Find<TextBlock>("DropZoneChoiceText").IsEffectivelyVisible, "Clear empties the strip.");
    await admin.ViewModel.Upload.UploadFilesCommand.ExecuteAsync(new IUploadSource[] { new LiveUploadSource(LiveUpload.FileNameFor(runIds[2]), LiveUpload.SyntheticPdf(runIds[2])) });
    rows.Add(await SearchableRowAsync(admin, runIds[2], ct));
    LiveSession.Expect(!rows[2].HasGiven, "The third upload got nothing.");

    List<LiveUpload> uploads = [];
    for (int i = 0; i < 3; i++)
    {
      BundleDetails details = await admin.ApiClient.GetBundleDetailsAsync(rows[i].Entry.BundleId, ct);
      uploads.Add(new LiveUpload(details.BundleId, details.DocumentNumber, runIds[i], LiveUpload.FileNameFor(runIds[i]), LiveUpload.PageCount));
      if (i < 2)
      {
        LiveSession.Expect(details.DocumentType?.Name == names.Type && (details.Tags ?? []).Any(t => t.Name == names.Tag), $"Upload {i + 1} has the type and tag on the server.");
      }
    }

    admin.PressKey(Key.Escape, PhysicalKey.Escape);
    return uploads;
  }

  // The inspector: title (Saved · Undo, Undo, again), type, tag, and a tag created from "+ Add".
  private static async Task EditInTheInspectorAsync(LiveSession admin, LiveUpload third, Names names, List<(MetadataListKind, Guid)> created, CancellationToken ct)
  {
    admin.Reset();
    await admin.OpenAsync(third, ct);
    DocumentPropertiesViewModel properties = admin.ActiveDocument.Inspector.Properties;
    OpenInspector(admin);
    await admin.WaitForAsync(() => admin.Find<Control>("Inspector").IsEffectivelyVisible && properties.IsLoaded, "the inspector with the document's properties", ct);
    LiveSession.Expect(properties.CanChange, "The uploader may change the document.");
    string fallback = properties.DisplayTitle;

    await SetTitleAsync(admin, properties, names.Title, ct);
    await admin.WaitForAsync(() => properties.IsTitleSaved && admin.Find<Control>("TitleSavedNotice").IsEffectivelyVisible, "Saved · Undo beside the title", ct);
    admin.SaveScreenshot("properties-saved");
    admin.Click(admin.Find<Button>("TitleUndoButton"));
    await admin.WaitForAsync(() => properties.StoredTitle is null && properties.DisplayTitle == fallback, "Undo to restore the fallback title", ct);
    await SetTitleAsync(admin, properties, names.Title, ct);
    await admin.WaitForAsync(() => properties.StoredTitle == names.Title, "the title to be set again", ct);

    admin.Click(admin.Find<Button>("DocumentTypePickerButton"));
    await admin.WaitForAsync(() => admin.InPopup<Button>("DocumentTypePopup").Any(b => Equals(b.Content, names.Type)), "the type picker", ct);
    LiveSession.ClickInPopup(admin.InPopup<Button>("DocumentTypePopup").First(b => Equals(b.Content, names.Type)));
    await admin.WaitForAsync(() => properties.DocumentTypeText == names.Type && properties.IsTypeSaved, "the type to save", ct);

    admin.Click(admin.Find<Button>("AddTagButton"));
    await admin.WaitForAsync(() => admin.InPopup<Button>("AddTagPopup").Any(b => b.Name == "TagPickerMatch" && Equals(b.Content, names.Tag)), "the tag in + Add", ct);
    LiveSession.ClickInPopup(admin.InPopup<Button>("AddTagPopup").First(b => b.Name == "TagPickerMatch" && Equals(b.Content, names.Tag)));
    await admin.WaitForAsync(() => properties.Tags.Any(t => t.Chip.Name == names.Tag) && properties.IsTagsSaved, "the tag to be added", ct);

    // A second tag, created from + Add.
    admin.Click(admin.Find<Button>("AddTagButton"));
    await admin.WaitForAsync(() => admin.InPopup<TextBox>("AddTagPopup").Any(b => b.Name == "TagPickerFilterBox"), "+ Add's text box", ct);
    LiveSession.TypeInPopup(admin.InPopup<TextBox>("AddTagPopup").First(b => b.Name == "TagPickerFilterBox"), names.CreatedTag);
    await admin.WaitForAsync(() => admin.InPopup<Button>("AddTagPopup").Any(b => b.Name == "TagPickerCreateButton"), "the Create entry", ct);
    LiveSession.ClickInPopup(admin.InPopup<Button>("AddTagPopup").First(b => b.Name == "TagPickerCreateButton"));
    await admin.WaitForAsync(() => admin.InPopup<Button>("AddTagPopup").Any(b => b.Name == "TagPickerConfirmCreate"), "the colour choice", ct);
    LiveSession.ClickInPopup(admin.InPopup<Button>("AddTagPopup").First(b => b.Name == "TagPickerConfirmCreate"));
    await admin.WaitForAsync(() => properties.Tags.Any(t => t.Chip.Name == names.CreatedTag), "the created tag on the document", ct);
    created.Add((MetadataListKind.Tags, properties.Tags.First(t => t.Chip.Name == names.CreatedTag).Id));

    // The first tag's name in another case is taken: no Create entry.
    admin.Click(admin.Find<Button>("AddTagButton"));
    await admin.WaitForAsync(() => admin.InPopup<TextBox>("AddTagPopup").Any(b => b.Name == "TagPickerFilterBox"), "+ Add's text box", ct);
    LiveSession.TypeInPopup(admin.InPopup<TextBox>("AddTagPopup").First(b => b.Name == "TagPickerFilterBox"), names.Tag.ToUpperInvariant());
    LiveSession.Expect(!properties.TagPicker.IsCreateOffered && admin.InPopup<Button>("AddTagPopup").All(b => b.Name != "TagPickerCreateButton"), "A taken name in another case offers no Create entry.");
    properties.IsTagPickerOpen = false;
    Dispatcher.UIThread.RunJobs();
    admin.SaveScreenshot("properties-inspector");
  }

  private static async Task SetTitleAsync(LiveSession admin, DocumentPropertiesViewModel properties, string title, CancellationToken ct)
  {
    admin.Click(admin.Find<Button>("InspectorEditButton"));
    await admin.WaitForAsync(() => properties.IsEditingTitle && admin.Find<TextBox>("InspectorTitleBox").IsEffectivelyVisible, "the title box", ct);
    TextBox box = admin.Find<TextBox>("InspectorTitleBox");
    admin.Click(box);
    box.SelectAll();
    admin.TypeText(title);
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    await admin.WaitForAsync(() => !properties.IsEditingTitle || properties.HasConflict || properties.HasError, "the title to save", ct);
  }

  // A title word finds the document; its tag chip filters by the tag (all three without the word); "No type" finds none.
  private static async Task SearchAndFilterAsync(LiveSession admin, Names names, IReadOnlyList<LiveUpload> uploads, CancellationToken ct)
  {
    admin.Reset();
    SearchViewModel search = admin.ViewModel.Search;
    await SearchUntilAsync(admin, names.Title, () => search.Results.Count == 1, "the title word to find the document (the Worker re-indexes it)", ct);
    SearchResultItem row = search.Results[0];
    LiveSession.Expect(row.BundleId == uploads[2].BundleId && row.Title == names.Title, $"The result shows the title ({row.Title}).");
    LiveSession.Expect(row.DocumentTypeName == names.Type && row.Tags.Any(t => t.Name == names.Tag), "The result shows the type and the tag.");
    admin.SaveScreenshot("properties-result-row");

    Control rowControl = admin.Find<ListBox>("ResultsList").ContainerFromIndex(0) ?? throw new LiveCheckFailedException("The result row is not shown.");
    Button chip = rowControl.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "ResultTagChip" && b.DataContext is TagChipItem { Name: var n } && n == names.Tag)
      ?? throw new LiveCheckFailedException("The row has no chip for the tag.");
    admin.Click(chip);
    await admin.WaitForAsync(() => !search.IsSearching && search.Filters.SelectedTags.Count == 1 && search.Results.Count == 1, "the tag chip to add its filter", ct);

    TextBox box = admin.Find<TextBox>("SearchBox");
    admin.Click(box);
    box.Clear();
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    await admin.WaitForAsync(() => !search.IsSearching && search.Results.Count == 3, "all three documents with the tag", ct);
    LiveSession.Expect(uploads.All(u => search.Results.Any(r => r.BundleId == u.BundleId)), "The three results are the run's uploads.");

    admin.Click(FilterCheckBox(admin, "No type"));
    await admin.WaitForAsync(() => !search.IsSearching && search.Results.Count == 0, "no document with the tag and no type", ct);
    admin.Click(FilterCheckBox(admin, "No type"));
    await admin.WaitForAsync(() => !search.IsSearching && search.Results.Count == 3, "the three documents again", ct);
  }

  // Bulk Tag removes the tag from the three, Undo puts it back.
  private static async Task BulkUntagAndUndoAsync(LiveSession admin, Names names, IReadOnlyList<LiveUpload> uploads, CancellationToken ct)
  {
    SearchViewModel search = admin.ViewModel.Search;
    for (int i = 0; i < 3; i++)
    {
      admin.Click(SelectBox(admin, i));
    }

    await admin.WaitForAsync(() => search.SelectionCount == 3, "three selected results", ct);
    admin.Click(admin.Find<Button>("BulkTagButton"));
    await admin.WaitForAsync(() => BulkOption(admin, names.Tag) is not null, "the bulk tag list", ct);
    LiveSession.ClickInPopup(BulkOption(admin, names.Tag) ?? throw new LiveCheckFailedException("No option for the tag."));
    LiveSession.ClickInPopup(admin.InPopup<Button>("BulkTagPopup").First(b => b.Name == "BulkTagApply"));
    await admin.WaitForAsync(() => !search.Bulk.IsBusy && search.Bulk.HasResult, "the bulk result", ct);
    LiveSession.Expect(search.Bulk.ResultText == "Untagged 3 documents" && !search.Bulk.HasFailures, $"Bulk Tag says 'Untagged 3 documents' (it says '{search.Bulk.ResultText}').");
    admin.SaveScreenshot("properties-selection-bar");
    foreach (LiveUpload upload in uploads)
    {
      BundleDetails details = await admin.ApiClient.GetBundleDetailsAsync(upload.BundleId, ct);
      LiveSession.Expect((details.Tags ?? []).All(t => t.Name != names.Tag), "The tag left every document.");
    }

    admin.Click(admin.Find<Button>("BulkUndoButton"));
    await admin.WaitForAsync(() => !search.Bulk.IsBusy && !search.Bulk.CanUndo, "Undo to finish", ct);
    foreach (LiveUpload upload in uploads)
    {
      BundleDetails details = await admin.ApiClient.GetBundleDetailsAsync(upload.BundleId, ct);
      LiveSession.Expect((details.Tags ?? []).Any(t => t.Name == names.Tag), "Undo put the tag back on every document.");
    }

    admin.Click(admin.Find<Button>("ClearSelectionButton"));
  }

  // A second writer changes the title while the admin edits it: the conflict notice, then Keep theirs.
  private static async Task ConflictAsync(LiveSession admin, LiveUpload third, Names names, CancellationToken ct)
  {
    admin.Reset();
    await admin.OpenAsync(third, ct);
    DocumentPropertiesViewModel properties = admin.ActiveDocument.Inspector.Properties;
    OpenInspector(admin);

    await admin.WaitForAsync(() => properties.IsLoaded, "the properties", ct);
    admin.Click(admin.Find<Button>("InspectorEditButton"));
    await admin.WaitForAsync(() => properties.IsEditingTitle, "the title box", ct);

    BundleDetails current = await admin.ApiClient.GetBundleDetailsAsync(third.BundleId, ct);
    await admin.ApiClient.UpdateBundlePropertiesAsync(third.BundleId, current.PropertiesVersion, BundlePropertiesChange.ForTitle(names.OtherTitle), ct);

    TextBox box = admin.Find<TextBox>("InspectorTitleBox");
    admin.Click(box);
    box.SelectAll();
    admin.TypeText("Mine " + names.Title);
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    await admin.WaitForAsync(() => properties.HasConflict && admin.Find<Control>("ConflictNotice").IsEffectivelyVisible, "the conflict notice", ct);
    admin.Note("Conflict: " + properties.ConflictText);
    admin.SaveScreenshot("properties-conflict");
    admin.Click(admin.Find<Button>("KeepTheirsButton"));
    await admin.WaitForAsync(() => !properties.HasConflict && properties.DisplayTitle == names.OtherTitle, "Keep theirs to show the other title", ct);
  }

  // The tag created from + Add is on Settings → Tags with its creator.
  private static async Task CreatorOnTheTagsPageAsync(LiveSession admin, Names names, string creator, CancellationToken ct)
  {
    admin.ViewModel.Documents.CloseAll();
    admin.Click(admin.Find<Button>("RailSettings"));
    admin.Click(admin.Find<Button>("NavTags"));
    await admin.ViewModel.Settings.Tags.LoadAsync();
    await admin.WaitForAsync(() => admin.ViewModel.Settings.Tags.Rows.Any(r => r.Name == names.CreatedTag), "the created tag on the Tags page", ct);
    MetadataListRow row = admin.ViewModel.Settings.Tags.Rows.Single(r => r.Name == names.CreatedTag);
    LiveSession.Expect(row.CreatedText.StartsWith(creator, StringComparison.Ordinal) && row.DocumentsText == "1 document", $"The created tag shows its creator and one document ({row.CreatedText}, {row.DocumentsText}).");
    admin.PressKey(Key.Escape, PhysicalKey.Escape);
  }

  // The window's user can read the document but not change it.
  private static async Task ReaderAsync(LiveSession session, LiveUpload third, Names names, CancellationToken ct)
  {
    LiveSession.Expect(!session.Find<Button>("RailSettings").IsEffectivelyVisible, "The user's rail has no Admin entry.");
    session.Reset();
    await session.OpenAsync(third, ct);
    DocumentPropertiesViewModel properties = session.ActiveDocument.Inspector.Properties;
    OpenInspector(session);
    await session.WaitForAsync(() => session.Find<Control>("Inspector").IsEffectivelyVisible && properties.IsLoaded, "the user's inspector", ct);
    Button pencil = session.Find<Button>("InspectorEditButton");
    Button add = session.Find<Button>("AddTagButton");
    LiveSession.Expect(!pencil.IsEffectivelyEnabled && Equals(ToolTip.GetTip(pencil), DocumentPropertiesViewModel.ReadOnlyReason), "The pencil is disabled with the read-only reason.");
    LiveSession.Expect(!add.IsEffectivelyEnabled && Equals(ToolTip.GetTip(add), DocumentPropertiesViewModel.ReadOnlyReason), $"+ Add is disabled with the read-only reason ({ToolTip.GetTip(add)}).");
    session.SaveScreenshot("properties-read-only");

    // The lists were loaded at sign-in, before the run's tag existed.
    await session.ViewModel.Search.Lists.LoadAsync(ct);
    session.ViewModel.Documents.ActivateSearch();
    await session.SearchForAsync(third, ct);
    session.Click(SelectBox(session, 0));
    session.Click(session.Find<Button>("BulkTagButton"));
    await session.WaitForAsync(() => BulkOption(session, names.Tag) is not null, "the user's bulk tag list", ct);
    LiveSession.ClickInPopup(BulkOption(session, names.Tag) ?? throw new LiveCheckFailedException("No option for the tag."));
    LiveSession.ClickInPopup(session.InPopup<Button>("BulkTagPopup").First(b => b.Name == "BulkTagApply"));
    BulkEditViewModel bulk = session.ViewModel.Search.Bulk;
    await session.WaitForAsync(() => !bulk.IsBusy && (bulk.HasResult || bulk.HasError), "the user's bulk result", ct);
    LiveSession.Expect(bulk.HasFailures && bulk.FailureText == "1 couldn't be changed", $"Bulk Tag reports the document as couldn't be changed ({bulk.ResultText}; {bulk.FailureText}; {bulk.ErrorText}).");
    session.Note("Reason: " + string.Join("; ", bulk.Failures.Select(f => f.ToString())));
    session.SaveScreenshot("properties-read-only-bulk");
    session.Click(session.Find<Button>("ClearSelectionButton"));
  }

  // The details toggle opens the inspector; an earlier check may have left it open, and a click would close it.
  private static void OpenInspector(LiveSession session)
  {
    ToggleButton details = session.Find<ToggleButton>("DetailsPanelButton");
    if (details.IsChecked != true)
    {
      session.Click(details);
    }
  }

  private static async Task<UploadRowViewModel> SearchableRowAsync(LiveSession admin, string runId, CancellationToken ct)
  {
    string fileName = LiveUpload.FileNameFor(runId);
    await WaitLongAsync(admin, () => admin.ViewModel.Processing.Rows.Any(r => r.FileName == fileName && r.IsSearchable), fileName + " to become searchable. Are the processing worker and the Worker running?", ct);
    return admin.ViewModel.Processing.Rows.First(r => r.FileName == fileName);
  }

  // Searches again until the condition holds: the Worker re-indexes changed documents through the outbox.
  private static async Task SearchUntilAsync(LiveSession admin, string query, Func<bool> condition, string what, CancellationToken ct)
  {
    TextBox box = admin.Find<TextBox>("SearchBox");
    DateTimeOffset deadline = admin.UtcNow + LiveUpload.IndexTimeout;
    while (true)
    {
      admin.Click(box);
      box.Clear();
      admin.TypeText(query);
      admin.PressKey(Key.Enter, PhysicalKey.Enter);
      await admin.WaitForAsync(() => !admin.ViewModel.Search.IsSearching, "the search to answer", ct);
      if (condition() || admin.UtcNow > deadline)
      {
        break;
      }

      await Task.Delay(TimeSpan.FromSeconds(1), ct);
    }

    LiveSession.Expect(condition(), "Timed out waiting for " + what + ".");
  }

  private static async Task WaitLongAsync(LiveSession session, Func<bool> condition, string what, CancellationToken ct)
  {
    DateTimeOffset deadline = session.UtcNow + Timeout;
    while (!condition() && session.UtcNow < deadline)
    {
      Dispatcher.UIThread.RunJobs();
      await Task.Delay(TimeSpan.FromMilliseconds(200), ct);
    }

    Dispatcher.UIThread.RunJobs();
    LiveSession.Expect(condition(), string.Format(CultureInfo.InvariantCulture, "Timed out after {0} s waiting for {1}.", Timeout.TotalSeconds, what));
  }

  private static Button Row(LiveSession session, string listName, string rowName, string entryName)
  {
    Dispatcher.UIThread.RunJobs();
    return session.Find<ItemsControl>(listName).GetVisualDescendants().OfType<Button>()
      .FirstOrDefault(b => b.Name == rowName && b.DataContext is MetadataListRow row && row.Name == entryName)
      ?? throw new LiveCheckFailedException($"{listName} has no row for {entryName}.");
  }

  private static CheckBox SelectBox(LiveSession session, int index)
  {
    Dispatcher.UIThread.RunJobs();
    Control row = session.Find<ListBox>("ResultsList").ContainerFromIndex(index) ?? throw new LiveCheckFailedException($"Result row {index + 1} is not shown.");
    return row.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "ResultSelectBox");
  }

  private static Button? BulkOption(LiveSession session, string tagName) =>
    session.InPopup<Button>("BulkTagPopup").FirstOrDefault(b => b.Name == "BulkTagOption" && b.DataContext is BulkTagOption option && option.Tag.Name == tagName);

  private static CheckBox FilterCheckBox(LiveSession session, string label)
  {
    Dispatcher.UIThread.RunJobs();
    return session.Find<ItemsControl>("FilterDocumentTypes").GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(c => Equals(c.Content, label))
      ?? throw new LiveCheckFailedException($"The type filter has no '{label}' entry.");
  }

  private sealed record Names(string Tag, string CreatedTag, string Type, string Title, string OtherTitle);
}