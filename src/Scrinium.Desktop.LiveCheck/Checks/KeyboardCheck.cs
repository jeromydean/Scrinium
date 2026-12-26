using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-31: tagging and typing from the results against the running stack, with keys only. A second window signed in as the
/// dev admin (a Records manager) finds a fresh document with Ctrl+K, tags it twice with T without closing the picker,
/// sets its type with Y, takes the type back with Ctrl+Z, adds the last tag again with Shift+T, and opens the document,
/// where T and Y open the inspector's pickers. The server is asked after each change. The run's tags and type are
/// archived at the end.
/// </summary>
public sealed class KeyboardCheck : ILiveCheck
{
  private const string TagColor = "blue";

  public string Name => "keyboard";

  public string Description => "tags a result, sets its type and undoes it with keys only (T, Y, Ctrl+Z, Shift+T), then T and Y in the document; keyboard-* screenshots";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveWitness witness = session.Witness
      ?? throw new LiveCheckFailedException($"No second user: run docker/ui-live-check.ps1, which sets {LiveCheckOptions.WitnessTokenVariable}.");
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    Names names = new("keys-one-" + runId[..12], "keys-two-" + runId[..12], "Keys type " + runId[..12]);
    LiveUpload upload = await LiveUpload.CreateAsync(witness.ApiClient, runId, TimeProvider.System, ct);
    List<(MetadataListKind Kind, Guid Id)> created = [];

    MainWindowViewModel adminViewModel = witness.ViewModel;
    MainWindow adminWindow = new() { DataContext = adminViewModel, Width = 1440, Height = 900 };
    // WebView2 can't run headless (as in the main window).
    adminWindow.PageWebViewFactory = () => null;
    try
    {
      foreach ((MetadataListKind kind, string name, string? color) in new[]
      {
        (MetadataListKind.Tags, names.First, TagColor),
        (MetadataListKind.Tags, names.Second, TagColor),
        (MetadataListKind.DocumentTypes, names.Type, (string?)null),
      })
      {
        AdminListEntry entry = await witness.ApiClient.CreateAdminListEntryAsync(kind, new ListEntryChange(name, color, null), ct);
        created.Add((kind, entry.Id));
      }

      adminWindow.Show();
      await adminViewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();
      LiveSession.Expect(adminViewModel.IsSignedIn, "The admin window signed in: " + adminViewModel.SignInError);
      LiveSession admin = session.For(adminWindow, adminViewModel, witness.ApiClient, upload);
      // The witness's view model is shared with the checks before, whose filters would hide the document.
      admin.Reset();

      // The witness's lists may be from before the run's tags and type.
      await adminViewModel.Search.Lists.LoadAsync(ct);

      await FindAsync(admin, upload, ct);
      await TagTwiceAsync(admin, upload, names, ct);
      await TypeAndUndoAsync(admin, upload, names, ct);
      await LastTagAsync(admin, upload, names, ct);
      await DocumentKeysAsync(admin, upload, ct);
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

      adminWindow.Close();
    }
  }

  // Ctrl+K, the run's word, Enter, then Down from the search box to the first result.
  private static async Task FindAsync(LiveSession admin, LiveUpload upload, CancellationToken ct)
  {
    admin.PressKey(Key.K, PhysicalKey.K, RawInputModifiers.Control, null);
    LiveSession.Expect(admin.Find<TextBox>("SearchBox").IsKeyboardFocusWithin, "Ctrl+K goes to the search box.");
    admin.TypeText(upload.RunId);
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    SearchViewModel search = admin.ViewModel.Search;
    await admin.WaitForAsync(() => !search.IsSearching && search.Results.Count == 1 && search.Results[0].BundleId == upload.BundleId, "the document in the results", ct);
    admin.PressKey(Key.Down, PhysicalKey.ArrowDown);
    LiveSession.Expect(admin.Find<ListBox>("ResultsList").IsKeyboardFocusWithin, "Down goes from the search box to the results.");
  }

  // T, a name, Enter, another name, Enter: both tags, and the picker stays open until Enter on the empty box.
  private static async Task TagTwiceAsync(LiveSession admin, LiveUpload upload, Names names, CancellationToken ct)
  {
    admin.PressKey(Key.T, PhysicalKey.T);
    ResultTaggingViewModel tagging = admin.ViewModel.Search.Tagging;
    await admin.WaitForAsync(() => tagging.IsOpen && IsFocused(admin, "RowTagPopup", "TagPickerFilterBox"), "T to open the tag picker with the focus in its box", ct);
    admin.TypeText(names.First);
    admin.SaveScreenshot("keyboard-tag-picker");
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    admin.TypeText(names.Second);
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    LiveSession.Expect(tagging.IsOpen, "The picker stays open for more tags.");
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    LiveSession.Expect(!tagging.IsOpen, "Enter on the empty box closes the picker.");
    BulkEditViewModel changes = admin.ViewModel.Search.Bulk;
    await admin.WaitForAsync(() => !changes.IsBusy && changes.ResultText?.Contains(names.Second, StringComparison.Ordinal) == true, "the second tag's result: " + changes.ErrorText, ct);
    admin.Note("Result: " + changes.ResultText);
    await ExpectTagsAsync(admin, upload, [names.First, names.Second], ct);
    admin.SaveScreenshot("keyboard-tagged");
  }

  // Y, part of the name, Enter sets the type; Ctrl+Z takes it back.
  private static async Task TypeAndUndoAsync(LiveSession admin, LiveUpload upload, Names names, CancellationToken ct)
  {
    BulkEditViewModel changes = admin.ViewModel.Search.Bulk;
    admin.PressKey(Key.Y, PhysicalKey.Y);
    await admin.WaitForAsync(() => IsFocused(admin, "BulkTypePopup", "BulkTypeFilterBox"), "Y to open the type picker with the focus in its box", ct);
    admin.TypeText(names.Type);
    admin.SaveScreenshot("keyboard-type-picker");
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    await admin.WaitForAsync(() => !changes.IsBusy && admin.ViewModel.Search.Results[0].DocumentTypeName == names.Type, "the type on the row: " + changes.ErrorText, ct);
    BundleDetails typed = await admin.ApiClient.GetBundleDetailsAsync(upload.BundleId, ct);
    LiveSession.Expect(typed.DocumentType?.Name == names.Type, "The server has the type.");
    admin.SaveScreenshot("keyboard-typed");

    admin.PressKey(Key.Z, PhysicalKey.Z, RawInputModifiers.Control, null);
    await admin.WaitForAsync(() => !changes.IsBusy && admin.ViewModel.Search.Results[0].DocumentTypeName is null, "Ctrl+Z to take the type back: " + changes.ErrorText, ct);
    BundleDetails undone = await admin.ApiClient.GetBundleDetailsAsync(upload.BundleId, ct);
    LiveSession.Expect(undone.DocumentType is null, "The server has no type after Ctrl+Z.");
    await ExpectTagsAsync(admin, upload, [names.First, names.Second], ct);
  }

  // Another client removes the second tag; Shift+T adds it again, Ctrl+Z takes it back.
  private static async Task LastTagAsync(LiveSession admin, LiveUpload upload, Names names, CancellationToken ct)
  {
    BundleDetails details = await admin.ApiClient.GetBundleDetailsAsync(upload.BundleId, ct);
    Guid second = (details.Tags ?? []).Single(t => t.Name == names.Second).Id;
    await admin.ApiClient.RemoveBundleTagAsync(upload.BundleId, second, ct);
    await ExpectTagsAsync(admin, upload, [names.First], ct);

    BulkEditViewModel changes = admin.ViewModel.Search.Bulk;
    admin.PressKey(Key.T, PhysicalKey.T, RawInputModifiers.Shift, "T");
    await admin.WaitForAsync(() => !changes.IsBusy && changes.CanUndo, "Shift+T to add the last tag: " + changes.ErrorText, ct);
    await ExpectTagsAsync(admin, upload, [names.First, names.Second], ct);
    admin.PressKey(Key.Z, PhysicalKey.Z, RawInputModifiers.Control, null);
    await admin.WaitForAsync(() => !changes.IsBusy && !changes.CanUndo, "Ctrl+Z to take the tag back: " + changes.ErrorText, ct);
    await ExpectTagsAsync(admin, upload, [names.First], ct);
  }

  // Enter opens the document; T and Y open its inspector's pickers, with the inspector closed before.
  private static async Task DocumentKeysAsync(LiveSession admin, LiveUpload upload, CancellationToken ct)
  {
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    await admin.WaitForAsync(() => admin.ViewModel.Documents.ActiveDocument is { IsLoading: false } document && document.BundleId == upload.BundleId, "Enter to open the document", ct);
    DocumentPropertiesViewModel properties = admin.ActiveDocument.Inspector.Properties;
    admin.PressKey(Key.T, PhysicalKey.T);
    await admin.WaitForAsync(() => IsFocused(admin, "AddTagPopup", "TagPickerFilterBox"), "T to open the inspector's tag picker", ct);
    admin.SaveScreenshot("keyboard-document-tag");
    admin.PressKey(Key.Escape, PhysicalKey.Escape);
    await admin.WaitForAsync(() => !properties.IsTagPickerOpen, "Esc to close the tag picker", ct);
    admin.PressKey(Key.Y, PhysicalKey.Y);
    await admin.WaitForAsync(() => admin.InPopup<TextBox>("DocumentTypePopup").Any(b => b.IsKeyboardFocusWithin), "Y to open the inspector's type picker", ct);
    admin.SaveScreenshot("keyboard-document-type");
    admin.PressKey(Key.Escape, PhysicalKey.Escape);
  }

  private static bool IsFocused(LiveSession admin, string popupName, string boxName) =>
    admin.InPopup<TextBox>(popupName).Any(b => b.Name == boxName && b.IsKeyboardFocusWithin);

  private static async Task ExpectTagsAsync(LiveSession admin, LiveUpload upload, IReadOnlyList<string> names, CancellationToken ct)
  {
    BundleDetails details = await admin.ApiClient.GetBundleDetailsAsync(upload.BundleId, ct);
    List<string> tags = [.. (details.Tags ?? []).Select(t => t.Name).Order(StringComparer.Ordinal)];
    LiveSession.Expect(tags.SequenceEqual(names.Order(StringComparer.Ordinal)), $"The server has the tags {string.Join(", ", names)} (it has {string.Join(", ", tags)}).");
  }

  private sealed record Names(string First, string Second, string Type);
}