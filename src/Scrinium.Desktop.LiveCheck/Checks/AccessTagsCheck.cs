using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.Api;
using Scrinium.Client.Metadata;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// POC-5b: Access tags against the running stack. A second window signed in as the dev admin (an Access administrator)
/// creates an Access tag in Admin → Access tags (engineering gets Write and keeps Read; scrinium-admins may add it,
/// engineering may remove it), sees it on the routing map, uploads a document and adds the tag in the inspector through
/// the "what changes" notice, and sees the shield chip and the read-only "from tag" row. The window's user (in
/// engineering, not in scrinium-admins) finds the document with "Routed to me", may edit it, isn't offered the tag in
/// "+ Add", and removes it through the notice ("You will lose Write…"), which leaves the inspector read-only and a
/// hand-off row. The admin adds the tag again, lowers the grant to Read through the impact confirmation and waits for
/// "Updating" to finish; the user's pencil is then disabled, and the user has no Admin. The tag is removed and archived
/// at the end.
/// </summary>
public sealed class AccessTagsCheck : ILiveCheck
{
  // The dev realm's groups (docker/keycloak/import): 'user' is in engineering and not in scrinium-admins.
  private const string GrantedGroup = "engineering";
  private const string AdderGroup = "scrinium-admins";

  public string Name => "access-tags";

  public string Description => "Access administrator creates an Access tag and routes a document with it; a member of the granted group finds it with Routed to me, removes the tag and loses Write; a grant change re-indexes";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveWitness witness = session.Witness
      ?? throw new LiveCheckFailedException($"No second user: run docker/ui-live-check.ps1, which sets {LiveCheckOptions.WitnessTokenVariable}.");
    await session.WaitForAsync(() => session.ViewModel.Profile is not null, "the user's profile", ct);
    LiveSession.Expect(!session.ViewModel.CanManageAccessTags, "The window's user isn't an Access administrator (run the check as 'user', the default).");

    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string tagName = "live-access-" + runId[..12];
    LiveUpload upload = await LiveUpload.CreateAsync(witness.ApiClient, runId, TimeProvider.System, ct);
    session.Note($"Witness: {witness.UserName}; document {upload.DocumentNumber}; tag {tagName}.");
    Guid? tagId = null;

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
      LiveSession admin = session.For(adminWindow, adminViewModel, witness.ApiClient, upload);
      await admin.WaitForAsync(() => adminViewModel.CanManageAccessTags, "the admin's profile with access-tags.manage (the Access administrator role)", ct);

      admin.Note("Step: Admin → Access tags: a new Access tag.");
      tagId = await CreateAccessTagAsync(admin, tagName, ct);
      admin.Note("Step: Inspector: add the tag through the notice.");
      await AddInTheInspectorAsync(admin, upload, tagName, ct);
      admin.Note("Step: Bulk: the notice.");
      await BulkNoticeAsync(admin, upload, tagName, ct);
      admin.Note("Step: The routed user removes the tag.");
      await RoutedUserRemovesAsync(session, upload, tagName, ct);
      admin.Note("Step: The hand-off row.");
      await HandOffRowAsync(admin, ct);
      admin.Note("Step: Add again, then lower the grant to Read.");
      await AddAgainAndLowerAsync(admin, tagName, ct);
      admin.Note("Step: The user after the grant change.");
      await UserAfterTheChangeAsync(session, upload, ct);
    }
    finally
    {
      // Repeated runs mustn't fill the pickers.
      if (tagId is { } id)
      {
        try
        {
          await witness.ApiClient.RemoveBundleTagAsync(upload.BundleId, id, ct);
        }
        catch (ScriniumApiException ex)
        {
          session.Note($"Couldn't remove the tag from the document: {ex.Message}");
        }

        try
        {
          await witness.ApiClient.ArchiveAccessTagAsync(id, ct);
        }
        catch (ScriniumApiException ex)
        {
          session.Note($"Couldn't archive the Access tag {id}: {ex.Message}");
        }
      }

      adminViewModel.Settings.IsShown = false;
      adminWindow.Close();
    }
  }

  // Admin → Access tags: New, a name, a grant with keep Read, who may add and remove, Save; then the routing map.
  private static async Task<Guid> CreateAccessTagAsync(LiveSession admin, string tagName, CancellationToken ct)
  {
    AccessTagListViewModel page = admin.ViewModel.Settings.AccessTags;
    admin.Click(admin.Find<Button>("RailSettings"));
    LiveSession.Expect(admin.Find<Button>("NavAccessTags").IsEffectivelyEnabled, "Admin → Access tags is enabled for an Access administrator.");
    admin.Click(admin.Find<Button>("NavAccessTags"));
    await admin.WaitForAsync(() => admin.ViewModel.Settings.IsAccessTagsSelected && !page.IsLoading && page.Error is null, "the Access tags page to load: " + page.Error, ct);

    admin.Click(admin.Find<Button>("NewAccessTagButton"));
    await admin.WaitForAsync(() => page.IsEditorOpen, "the side panel", ct);
    ClickShown(admin, admin.Find<TextBox>("AccessTagNameBox"));
    admin.TypeText(tagName);

    await FindGroupAsync(admin, page, GrantedGroup, ct);
    ClickShown(admin, GroupButton(admin, "AccessTagGrantGroupButton", GrantedGroup));
    ClickShown(admin, GroupButton(admin, "AccessTagRemoverGroupButton", GrantedGroup));
    await admin.WaitForAsync(() => page.EditGrants.Count == 1 && page.EditRemovers.Count == 1, "the grant and the remover", ct);
    CheckBox keepRead = Descendant<CheckBox>(admin, "AccessTagGrants", "AccessTagGrantKeepRead");
    ClickShown(admin, keepRead);
    LiveSession.Expect(page.EditGrants[0] is { Level: "Write", KeepReadAfterHandOff: true }, "The grant is Write with keep Read.");

    await FindGroupAsync(admin, page, AdderGroup, ct);
    ClickShown(admin, GroupButton(admin, "AccessTagAdderGroupButton", AdderGroup));
    await admin.WaitForAsync(() => page.EditAdders.Count == 1, "the adder", ct);
    admin.SaveScreenshot("access-tags-side-panel");

    ClickShown(admin, admin.Find<Button>("AccessTagSaveButton"));
    await admin.WaitForAsync(() => !page.IsEditorOpen && page.Rows.Any(r => r.Name == tagName), "the new Access tag in the list: " + page.EditorError, ct);
    AccessTagRow row = page.Rows.Single(r => r.Name == tagName);
    admin.Note($"Row: {row.GrantsText.ReplaceLineEndings("; ")} | added by {row.AddedByText} | removed by {row.RemovedByText} | {row.DocumentsText}");
    LiveSession.Expect(row.GrantsText.Contains("Write · keeps Read", StringComparison.Ordinal), $"The row shows the Write grant with keep Read ({row.GrantsText}).");
    admin.SaveScreenshot("access-tags-page");

    admin.Click(admin.Find<Button>("AccessTagMapViewButton"));
    await admin.WaitForAsync(() => page.IsRoutingMapShown && page.MapColumns.Contains(tagName), "the routing map's column for the tag", ct);
    LiveSession.Expect(page.MapRows.Any(r => string.Equals(r.GroupName, GrantedGroup, StringComparison.OrdinalIgnoreCase)), "The routing map has a row for the granted group.");
    admin.SaveScreenshot("access-tags-routing-map");
    admin.Click(admin.Find<Button>("AccessTagListViewButton"));

    // The pickers' lists learn the new tag.
    await admin.ViewModel.Search.Lists.LoadAsync(ct);
    admin.PressKey(Key.Escape, PhysicalKey.Escape);
    return row.Entry.Id;
  }

  private static async Task FindGroupAsync(LiveSession admin, AccessTagListViewModel page, string group, CancellationToken ct)
  {
    TextBox box = admin.Find<TextBox>("AccessTagGroupSearchBox");
    ClickShown(admin, box);
    box.SelectAll();
    admin.TypeText(group);
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    await admin.WaitForAsync(
      () => page.GroupResults.Any(g => string.Equals(g.DisplayName, group, StringComparison.OrdinalIgnoreCase)),
      $"the group search to find {group} (found: {string.Join(", ", page.GroupResults.Select(g => g.DisplayName))})",
      ct);
  }

  // The admin opens the document, adds the tag through the notice, and sees the shield chip and the "from tag" row.
  private static async Task AddInTheInspectorAsync(LiveSession admin, LiveUpload upload, string tagName, CancellationToken ct)
  {
    admin.Reset();
    await admin.OpenAsync(upload, ct);
    DocumentPropertiesViewModel properties = admin.ActiveDocument.Inspector.Properties;
    OpenInspector(admin);
    await admin.WaitForAsync(() => admin.Find<Control>("Inspector").IsEffectivelyVisible && properties.IsLoaded, "the inspector with the document's properties", ct);

    admin.Click(admin.Find<Button>("AddTagButton"));
    await admin.WaitForAsync(() => AccessMatch(admin, tagName) is not null, "the Access tag under the picker's separator", ct);
    LiveSession.Expect(admin.InPopup<Button>("AddTagPopup").All(b => b.Name != "TagPickerMatch" || !Equals(b.Content, tagName)), "The Access tag isn't among the plain Tags.");
    LiveSession.ClickInPopup(AccessMatch(admin, tagName) ?? throw new LiveCheckFailedException("No picker entry for the Access tag."));

    await admin.WaitForAsync(() => properties.Notice.IsOpen, "the what-changes notice", ct);
    string[] lines = [.. properties.Notice.Lines.Select(l => l.Text)];
    admin.Note("Notice: " + string.Join("; ", lines));
    LiveSession.Expect(lines.Any(l => l.Contains("gets Write", StringComparison.Ordinal) && l.Contains(GrantedGroup, StringComparison.OrdinalIgnoreCase)), "The notice says the granted group gets Write.");
    admin.SaveScreenshot("access-tags-notice-inspector");
    LiveSession.ClickInPopup(admin.InPopup<Button>("AccessTagNoticePopup").First(b => b.Name == "AccessTagNoticeConfirm"));
    await admin.WaitForAsync(() => properties.Tags.Any(t => t.Chip.Name == tagName && t.IsAccess) && properties.IsTagsSaved, "the Access tag to be added", ct);
    LiveSession.Expect(admin.Find<ItemsControl>("InspectorTags").GetVisualDescendants().OfType<Control>().Any(c => c.Name == "InspectorTagShield" && c.IsEffectivelyVisible), "The inspector's chip shows the shield.");

    admin.Click(admin.Find<Button>("InspectorTabAccess"));
    AccessListViewModel list = admin.ActiveDocument.Inspector.AccessList;
    await list.LoadAsync();
    await admin.WaitForAsync(() => list.IsLoaded && !list.IsBusy && list.Entries.Any(e => e.IsFromTag), "the access section's from-tag row", ct);
    AccessEntryItem fromTag = list.Entries.First(e => e.IsFromTag);
    admin.Note("Entries: " + string.Join("; ", list.Entries.Select(e => $"{e.DisplayName} ({e.Level}, {e.SourceText})")));
    LiveSession.Expect(!fromTag.IsLevelEditable && !fromTag.CanRemove && fromTag.SourceText.Contains(tagName, StringComparison.Ordinal), "The from-tag row is read-only and names the tag.");
    admin.SaveScreenshot("access-tags-access-section");
  }

  // The admin's result row shows the shield once the Worker re-indexed; bulk Tag on it asks with the notice, and Cancel changes nothing.
  private static async Task BulkNoticeAsync(LiveSession admin, LiveUpload upload, string tagName, CancellationToken ct)
  {
    admin.Reset();
    SearchViewModel search = admin.ViewModel.Search;
    await SearchUntilAsync(admin, upload.RunId, () => search.Results.Count == 1 && search.Results[0].Tags.Any(t => t.Name == tagName && t.IsAccess), "the result row's shield chip (the Worker re-indexes the document)", ct);
    Control rowControl = admin.Find<ListBox>("ResultsList").ContainerFromIndex(0) ?? throw new LiveCheckFailedException("The result row is not shown.");
    LiveSession.Expect(rowControl.GetVisualDescendants().Any(c => c is Control { Name: "ResultTagShield", IsEffectivelyVisible: true }), "The result row's chip shows the shield.");
    admin.SaveScreenshot("access-tags-result-row");

    admin.Click(rowControl.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "ResultSelectBox"));
    await admin.WaitForAsync(() => search.SelectionCount == 1, "the selected result", ct);
    admin.Click(admin.Find<Button>("BulkTagButton"));
    await admin.WaitForAsync(() => BulkOption(admin, tagName) is not null, "the bulk tag list", ct);
    LiveSession.ClickInPopup(BulkOption(admin, tagName) ?? throw new LiveCheckFailedException("No bulk option for the Access tag."));
    LiveSession.ClickInPopup(admin.InPopup<Button>("BulkTagPopup").First(b => b.Name == "BulkTagApply"));
    await admin.WaitForAsync(() => search.Bulk.Notice.IsOpen, "the bulk notice", ct);
    admin.Note("Bulk notice: " + string.Join("; ", search.Bulk.Notice.Lines.Select(l => l.Text)));
    LiveSession.Expect(search.Bulk.Notice.Lines.Count > 0, "The bulk notice lists what changes.");
    admin.SaveScreenshot("access-tags-notice-bulk");
    LiveSession.ClickInPopup(admin.InPopup<Button>("BulkAccessTagNoticePopup").First(b => b.Name == "AccessTagNoticeCancel"));
    await admin.WaitForAsync(() => !search.Bulk.Notice.IsOpen && !search.Bulk.IsBusy, "Cancel to close the bulk notice", ct);
    BundleDetails details = await admin.ApiClient.GetBundleDetailsAsync(upload.BundleId, ct);
    LiveSession.Expect((details.Tags ?? []).Any(t => t.Name == tagName), "Cancel left the Access tag on the document.");
    admin.Click(admin.Find<Button>("ClearSelectionButton"));
  }

  // The user turns on Routed to me, finds the document, may edit it, isn't offered the tag, and removes it.
  private static async Task RoutedUserRemovesAsync(LiveSession session, LiveUpload upload, string tagName, CancellationToken ct)
  {
    // The lists were loaded at sign-in, before the run's tag existed.
    await session.ViewModel.Search.Lists.LoadAsync(ct);
    session.Reset();
    SearchFiltersViewModel filters = session.ViewModel.Search.Filters;
    await session.WaitForAsync(() => filters.HasRoutedTags, "the user's lists to have an Access tag routed to engineering", ct);
    await session.SearchForAsync(upload, ct);
    ToggleSwitch routed = session.Find<ToggleSwitch>("RoutedToMeToggle");
    LiveSession.Expect(routed.IsEffectivelyEnabled, "Routed to me is enabled.");
    session.Click(routed);
    await session.WaitForAsync(
      () => filters.RoutedToMe && !session.ViewModel.Search.IsSearching && session.ViewModel.Search.Results.Any(r => r.BundleId == upload.BundleId),
      "Routed to me to find the document",
      ct);
    session.SaveScreenshot("access-tags-routed-to-me");

    await session.OpenAsync(upload, ct);
    DocumentPropertiesViewModel properties = session.ActiveDocument.Inspector.Properties;
    OpenInspector(session);
    session.Click(session.Find<Button>("InspectorTabDetails"));
    await session.WaitForAsync(() => session.Find<Control>("Inspector").IsEffectivelyVisible && properties.IsLoaded, "the user's inspector", ct);
    LiveSession.Expect(session.Find<Button>("InspectorEditButton").IsEffectivelyEnabled, "The pencil is enabled: Write through the tag.");

    // On a fresh stack the user may add nothing at all, and "+ Add" is disabled with the reason; otherwise its picker
    // must not list the Access tag.
    Button add = session.Find<Button>("AddTagButton");
    if (add.IsEffectivelyEnabled)
    {
      session.Click(add);
      await session.WaitForAsync(() => session.InPopup<Control>("AddTagPopup").Count > 0, "+ Add's picker", ct);
      LiveSession.Expect(AccessMatch(session, tagName) is null, "+ Add doesn't offer the Access tag: only scrinium-admins may add it.");
      properties.IsTagPickerOpen = false;
      Dispatcher.UIThread.RunJobs();
    }
    else
    {
      session.Note("+ Add is disabled: " + ToolTip.GetTip(add));
      LiveSession.Expect(properties.TagPicker.AccessMatches.All(t => t.Name != tagName), "+ Add doesn't offer the Access tag: only scrinium-admins may add it.");
    }

    Button remove = session.Find<ItemsControl>("InspectorTags").GetVisualDescendants().OfType<Button>()
      .FirstOrDefault(b => b.Name == "InspectorTagRemove" && b.DataContext is PropertyTagItem item && item.Chip.Name == tagName)
      ?? throw new LiveCheckFailedException("The Access tag's chip has no remove button.");
    LiveSession.Expect(remove.IsEffectivelyEnabled, "The user may remove the Access tag (engineering may remove it).");
    session.Click(remove);
    await session.WaitForAsync(() => properties.Notice.IsOpen, "the what-changes notice", ct);
    string[] lines = [.. properties.Notice.Lines.Select(l => l.Text)];
    session.Note("Notice: " + string.Join("; ", lines));
    LiveSession.Expect(properties.Notice.Lines.Count > 0 && properties.Notice.Lines[0] is { IsAboutCaller: true, Text: "You will lose Write on this document" }, "The notice's first line says the user will lose Write.");
    LiveSession.Expect(lines.Any(l => l.Contains(GrantedGroup, StringComparison.OrdinalIgnoreCase) && l.EndsWith("keeps Read", StringComparison.Ordinal)), "The notice says the granted group keeps Read.");
    session.SaveScreenshot("access-tags-notice-remove");
    LiveSession.ClickInPopup(session.InPopup<Button>("AccessTagNoticePopup").First(b => b.Name == "AccessTagNoticeConfirm"));
    await session.WaitForAsync(
      () => !properties.Notice.IsOpen && properties.IsLoaded && !properties.CanEdit && properties.Tags.All(t => t.Chip.Name != tagName),
      "the inspector to turn read-only without the tag",
      ct);
    LiveSession.Expect(!session.Find<Button>("InspectorEditButton").IsEffectivelyEnabled, "The pencil is disabled after losing Write.");
    session.SaveScreenshot("access-tags-read-only");
  }

  // The admin's access section shows the hand-off row the removal left.
  private static async Task HandOffRowAsync(LiveSession admin, CancellationToken ct)
  {
    admin.Reset();
    await admin.OpenAsync(admin.Upload, ct);
    OpenInspector(admin);
    admin.Click(admin.Find<Button>("InspectorTabAccess"));
    AccessListViewModel list = admin.ActiveDocument.Inspector.AccessList;
    await admin.WaitForAsync(() => list.IsLoaded && !list.IsBusy, "the access list", ct);
    admin.Note("Entries: " + string.Join("; ", list.Entries.Select(e => $"{e.DisplayName} ({e.Level}, {e.SourceText})")));
    LiveSession.Expect(list.Entries.Any(e => e.IsHandOff && e.CanRemove), "The access section shows a removable hand-off row.");
    LiveSession.Expect(list.Entries.All(e => !e.IsFromTag), "The tag's row went with the tag.");
    admin.SaveScreenshot("access-tags-hand-off-row");
  }

  // The admin adds the tag again (the hand-off row goes) and lowers the grant to Read through the impact confirmation.
  private static async Task AddAgainAndLowerAsync(LiveSession admin, string tagName, CancellationToken ct)
  {
    DocumentPropertiesViewModel properties = admin.ActiveDocument.Inspector.Properties;
    admin.Click(admin.Find<Button>("InspectorTabDetails"));
    await admin.WaitForAsync(() => properties.IsLoaded, "the properties", ct);
    admin.Click(admin.Find<Button>("AddTagButton"));
    await admin.WaitForAsync(() => AccessMatch(admin, tagName) is not null, "the Access tag in + Add", ct);
    LiveSession.ClickInPopup(AccessMatch(admin, tagName) ?? throw new LiveCheckFailedException("No picker entry for the Access tag."));
    await admin.WaitForAsync(() => properties.Notice.IsOpen, "the what-changes notice", ct);
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    if (properties.Notice.IsOpen)
    {
      LiveSession.ClickInPopup(admin.InPopup<Button>("AccessTagNoticePopup").First(b => b.Name == "AccessTagNoticeConfirm"));
    }

    await admin.WaitForAsync(() => properties.Tags.Any(t => t.Chip.Name == tagName), "the Access tag to be added again", ct);
    AccessListViewModel list = admin.ActiveDocument.Inspector.AccessList;
    await list.LoadAsync();
    await admin.WaitForAsync(() => list.IsLoaded && !list.IsBusy, "the access list", ct);
    LiveSession.Expect(list.Entries.All(e => !e.IsHandOff) && list.Entries.Any(e => e.IsFromTag), "Adding the tag again replaced the hand-off row with the tag's row.");

    AccessTagListViewModel page = admin.ViewModel.Settings.AccessTags;
    admin.ViewModel.Documents.CloseAll();
    admin.Click(admin.Find<Button>("RailSettings"));
    admin.Click(admin.Find<Button>("NavAccessTags"));
    await page.LoadAsync();
    await admin.WaitForAsync(() => page.Rows.Any(r => r.Name == tagName && r.Entry.Documents == 1), "the Access tag on one document", ct);
    admin.Click(Descendant<Button>(admin, "AccessTagRows", "AccessTagRow", b => b.DataContext is AccessTagRow r && r.Name == tagName));
    await admin.WaitForAsync(() => page.IsEditorOpen && page.EditGrants.Count == 1, "the side panel with the grant", ct);
    ComboBox level = Descendant<ComboBox>(admin, "AccessTagGrants", "AccessTagGrantLevel");
    level.BringIntoView();
    level.SelectedItem = "Read";
    Dispatcher.UIThread.RunJobs();
    LiveSession.Expect(page.EditGrants[0].Level == "Read", "The grant's level is Read.");
    ClickShown(admin, admin.Find<Button>("AccessTagSaveButton"));
    await admin.WaitForAsync(() => page.IsConfirmingImpact, "the impact confirmation: " + page.EditorError, ct);
    string impact = admin.Find<TextBlock>("AccessTagImpactText").Text ?? string.Empty;
    LiveSession.Expect(impact.Contains("affects 1 document", StringComparison.Ordinal), $"The confirmation says it affects 1 document ({impact}).");
    admin.SaveScreenshot("access-tags-impact");
    ClickShown(admin, admin.Find<Button>("AccessTagImpactConfirmButton"));
    await admin.WaitForAsync(() => !page.IsEditorOpen, "the grant change to save: " + page.EditorError, ct);

    bool sawUpdating = page.Rows.Any(r => r.Name == tagName && r.IsUpdating);
    if (sawUpdating)
    {
      admin.SaveScreenshot("access-tags-updating");
    }

    DateTimeOffset deadline = admin.UtcNow + LiveUpload.IndexTimeout;
    while (page.Rows.Any(r => r.Name == tagName && r.IsUpdating) && admin.UtcNow < deadline)
    {
      await Task.Delay(TimeSpan.FromSeconds(1), ct);
      await page.LoadAsync();
      Dispatcher.UIThread.RunJobs();
    }

    AccessTagRow row = page.Rows.Single(r => r.Name == tagName);
    admin.Note($"After the change: {row.GrantsText.ReplaceLineEndings("; ")}; updating shown: {sawUpdating}.");
    LiveSession.Expect(!row.IsUpdating, "Updating finished (the pending count reached 0).");
    LiveSession.Expect(row.GrantsText.Contains("Read · keeps Read", StringComparison.Ordinal), $"The row shows the Read grant ({row.GrantsText}).");
    admin.PressKey(Key.Escape, PhysicalKey.Escape);
  }

  // After the grant change the user's reopened inspector is read-only, and the user has no Admin.
  private static async Task UserAfterTheChangeAsync(LiveSession session, LiveUpload upload, CancellationToken ct)
  {
    session.Reset();
    await session.OpenAsync(upload, ct);
    DocumentPropertiesViewModel properties = session.ActiveDocument.Inspector.Properties;
    OpenInspector(session);
    session.Click(session.Find<Button>("InspectorTabDetails"));
    await session.WaitForAsync(() => properties.IsLoaded, "the user's inspector", ct);
    LiveSession.Expect(!properties.CanEdit && !session.Find<Button>("InspectorEditButton").IsEffectivelyEnabled, "The user's pencil is disabled: the tag gives only Read now.");
    LiveSession.Expect(!session.Find<Button>("RailSettings").IsEffectivelyVisible, "The user's rail has no Admin entry.");
    session.Reset();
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

  // The side panel scrolls: bring the control into view before the real click.
  private static void ClickShown(LiveSession session, Control control)
  {
    control.BringIntoView();
    Dispatcher.UIThread.RunJobs();
    session.Click(control);
  }

  private static Button GroupButton(LiveSession admin, string buttonName, string group) =>
    Descendant<Button>(admin, "AccessTagGroupResults", buttonName, b => b.DataContext is PrincipalSummary p && string.Equals(p.DisplayName, group, StringComparison.OrdinalIgnoreCase));

  private static T Descendant<T>(LiveSession session, string containerName, string controlName, Func<T, bool>? match = null)
    where T : Control
  {
    Dispatcher.UIThread.RunJobs();
    return session.Find<Control>(containerName).GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == controlName && (match is null || match(c)))
      ?? throw new LiveCheckFailedException($"{containerName} has no {controlName}.");
  }

  private static Button? AccessMatch(LiveSession session, string tagName) =>
    session.InPopup<Button>("AddTagPopup").FirstOrDefault(b => b.Name == "TagPickerAccessMatch" && b.DataContext is TagSummary tag && tag.Name == tagName);

  private static Button? BulkOption(LiveSession session, string tagName) =>
    session.InPopup<Button>("BulkTagPopup").FirstOrDefault(b => b.Name == "BulkTagOption" && b.DataContext is BulkTagOption option && option.Tag.Name == tagName);

  // Searches again until the condition holds: the Worker re-indexes changed documents through the outbox.
  private static async Task SearchUntilAsync(LiveSession session, string query, Func<bool> condition, string what, CancellationToken ct)
  {
    TextBox box = session.Find<TextBox>("SearchBox");
    DateTimeOffset deadline = session.UtcNow + LiveUpload.IndexTimeout;
    while (true)
    {
      session.Click(box);
      box.Clear();
      session.TypeText(query);
      session.PressKey(Key.Enter, PhysicalKey.Enter);
      await session.WaitForAsync(() => !session.ViewModel.Search.IsSearching, "the search to answer", ct);
      if (condition() || session.UtcNow > deadline)
      {
        break;
      }

      await Task.Delay(TimeSpan.FromSeconds(1), ct);
    }

    LiveSession.Expect(condition(), "Timed out waiting for " + what + ".");
  }
}