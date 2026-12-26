using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// WORK-1: status, assignee and dates against the running stack. A second window signed in as the dev admin (a Records
/// manager) makes a type with three fresh statuses, uploads two documents of it and one without a type, and checks that new
/// documents start at the first status. It sets a status with S in the results and undoes it, sets the status (S again), the assignee
/// and an overdue due date in Details, finds the document with the quick filters and by clicking its status, sees that a
/// finished document is no longer overdue, changes two documents at once and clears the values again. The server is asked
/// after each change. The run's type and statuses are archived at the end.
/// </summary>
public sealed class WorkPropertiesCheck : ILiveCheck
{
  public string Name => "work-properties";

  public string Description => "Status (also with S), assignee and due date in the results, Details, the filters and the selection bar; work-* screenshots";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveWitness witness = session.Witness
      ?? throw new LiveCheckFailedException($"No second user: run docker/ui-live-check.ps1, which sets {LiveCheckOptions.WitnessTokenVariable}.");
    string runId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
    string suffix = " " + runId[..8];
    List<(MetadataListKind Kind, Guid Id)> created = [];

    MainWindowViewModel viewModel = witness.ViewModel;
    MainWindow window = new() { DataContext = viewModel, Width = 1440, Height = 900 };
    // WebView2 can't run headless (as in the main window).
    window.PageWebViewFactory = () => null;
    window.Show();
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      Dispatcher.UIThread.RunJobs();
      LiveSession.Expect(viewModel.IsSignedIn, "The admin window signed in: " + viewModel.SignInError);

      session.Note("Step: three statuses, a type with them and three uploads.");
      Guid received = await CreateAsync(witness, created, MetadataListKind.Statuses, new ListEntryChange("Received" + suffix, null, null) { Category = StatusCategories.New }, ct);
      Guid review = await CreateAsync(witness, created, MetadataListKind.Statuses, new ListEntryChange("In review" + suffix, null, null) { Category = StatusCategories.InProgress }, ct);
      Guid settled = await CreateAsync(witness, created, MetadataListKind.Statuses, new ListEntryChange("Settled" + suffix, null, null) { Category = StatusCategories.Done }, ct);
      Guid type = await CreateAsync(witness, created, MetadataListKind.DocumentTypes, new ListEntryChange("Live work" + suffix, null, null) { StatusIds = [received, review, settled] }, ct);
      LiveUpload first = await UploadAsync(session, witness, runId[..16] + "a", type, ct);
      LiveUpload second = await UploadAsync(session, witness, runId[..16] + "b", type, ct);
      LiveUpload untyped = await UploadAsync(session, witness, runId[..16] + "c", null, ct);
      BundleDetails fresh = await witness.ApiClient.GetBundleDetailsAsync(first.BundleId, ct);
      LiveSession.Expect(fresh.Status?.Id == received && fresh.AssignedTo is null && fresh.DueDate is null, "A new document starts at the type's first status, nobody's and without dates.");
      LiveSession.Expect((await witness.ApiClient.GetBundleDetailsAsync(untyped.BundleId, ct)).Status is null, "A document without a type has no status.");

      LiveSession admin = session.For(window, viewModel, witness.ApiClient, first);
      admin.Reset();
      await viewModel.Search.Lists.LoadAsync(ct);
      viewModel.Documents.ActivateSearch();
      await StatusByKeyAsync(admin, first, "In review" + suffix, received, review, ct);
      await DetailsAsync(admin, first, "In review" + suffix, review, ct);
      await FiltersAsync(admin, first, "In review" + suffix, review, ct);
      await FinishedIsNotOverdueAsync(admin, first, settled, ct);
      await SeveralAsync(admin, runId[..16], first, second, "Received" + suffix, received, ct);
      admin.Reset();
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

      window.Close();
    }
  }

  // S on the focused row, part of the name, Enter; then Ctrl+Z.
  private static async Task StatusByKeyAsync(LiveSession admin, LiveUpload upload, string name, Guid before, Guid status, CancellationToken ct)
  {
    admin.Note("Step: S in the results, then Ctrl+Z.");
    await admin.SearchForAsync(upload, ct);
    SearchViewModel search = admin.ViewModel.Search;
    BulkEditViewModel changes = search.Bulk;
    Control row = admin.Find<ListBox>("ResultsList").ContainerFromIndex(0) ?? throw new LiveCheckFailedException("The result row is not shown.");
    LiveSession.Expect(search.Results[0].Status?.Id == before, "The row shows the starting status.");
    admin.Click(admin.Find<TextBox>("SearchBox"));
    admin.PressKey(Key.Down, PhysicalKey.ArrowDown);
    LiveSession.Expect(row.IsKeyboardFocusWithin, "Down goes from the search box to the row.");
    admin.PressKey(Key.S, PhysicalKey.S);
    await admin.WaitForAsync(() => admin.InPopup<TextBox>("BulkStatusPopup").Any(b => b.Name == "BulkStatusFilterBox" && b.IsKeyboardFocusWithin), "S to open the status picker with the focus in its box", ct);
    SaveLightAndDark(admin, "work-status-key");
    admin.TypeText("review");
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    await admin.WaitForAsync(() => !changes.IsBusy && search.Results[0].Status?.Id == status, "the status on the row: " + changes.ErrorText, ct);
    LiveSession.Expect((await admin.ApiClient.GetBundleDetailsAsync(upload.BundleId, ct)).Status is { } set && set.Id == status && set.Name == name, "The server has the status.");
    admin.PressKey(Key.Z, PhysicalKey.Z, RawInputModifiers.Control, null);
    await admin.WaitForAsync(() => !changes.IsBusy && search.Results[0].Status?.Id == before, "Ctrl+Z to take the status back: " + changes.ErrorText, ct);
    LiveSession.Expect((await admin.ApiClient.GetBundleDetailsAsync(upload.BundleId, ct)).Status?.Id == before, "The server has the status from before.");
  }

  // The status with S in the open document, "Assign to me" and yesterday as the due date.
  private static async Task DetailsAsync(LiveSession admin, LiveUpload upload, string statusName, Guid status, CancellationToken ct)
  {
    admin.Note("Step: status, assignee and due date in Details.");
    await admin.OpenAsync(upload, ct);
    admin.PinDetails();
    DocumentPropertiesViewModel properties = admin.ActiveDocument.Inspector.Properties;
    await admin.WaitForAsync(() => properties.CanEdit && admin.Find<Button>("StatusPickerButton").IsEffectivelyVisible, "the document's values", ct);

    admin.PressKey(Key.S, PhysicalKey.S);
    await admin.WaitForAsync(() => admin.InPopup<TextBox>("StatusPopup").Any(b => b.IsKeyboardFocusWithin), "S to open the status picker with the focus in its box", ct);
    admin.SaveScreenshot("work-details-status");
    admin.TypeText("review");
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    await admin.WaitForAsync(() => properties.StatusText == statusName && properties.IsStatusSaved, "the status to be saved", ct);

    admin.Click(admin.Find<Button>("AssigneePickerButton"));
    await admin.WaitForAsync(() => admin.InPopup<Button>("AssigneePopup").Any(b => b.DataContext is AssigneeChoice { IsMe: true }), "\"Assign to me\"", ct);
    admin.SaveScreenshot("work-details-assignee");
    LiveSession.ClickInPopup(admin.InPopup<Button>("AssigneePopup").Single(b => b.DataContext is AssigneeChoice { IsMe: true }));
    await admin.WaitForAsync(() => properties.IsAssigneeSaved, "the assignee to be saved", ct);
    LiveSession.Expect(!properties.HasAssigneeWarning, "The uploader can open the document, so there is no warning.");

    admin.Click(admin.Find<Button>("AddRowButton"));
    LiveSession.ClickInPopup(admin.InPopup<Button>("AddRowPopup").Single(b => b.DataContext is DocumentDayItem { Field: PropertyField.DueDate }));
    CalendarDatePicker picker = admin.Window.GetVisualDescendants().OfType<CalendarDatePicker>()
      .Single(p => p.Name == "DayPicker" && p.IsEffectivelyVisible && p.DataContext is DocumentDayItem { Field: PropertyField.DueDate });
    DateOnly yesterday = Today(admin).AddDays(-1);
    picker.SelectedDate = yesterday.ToDateTime(TimeOnly.MinValue);
    await admin.WaitForAsync(() => properties.Days.Single(d => d.Field == PropertyField.DueDate).IsSaved, "the due date to be saved", ct);
    SaveLightAndDark(admin, "work-details");

    BundleDetails saved = await admin.ApiClient.GetBundleDetailsAsync(upload.BundleId, ct);
    LiveSession.Expect(saved.Status?.Id == status && saved.AssignedTo is { IsMe: true } && saved.DueDate == yesterday, $"The server has the values (due {saved.DueDate}).");
  }

  // Assigned to Me and Due: Overdue find it; so does a click on its status.
  private static async Task FiltersAsync(LiveSession admin, LiveUpload upload, string statusName, Guid status, CancellationToken ct)
  {
    admin.Note("Step: the filters.");
    admin.ViewModel.Documents.ActivateSearch();
    SearchViewModel search = admin.ViewModel.Search;
    await admin.SearchForAsync(upload, ct);
    await SearchUntilIndexedAsync(admin, upload, r => r.Status?.Id == status && r.DueText.Length > 0, "the new values in the index", ct);
    await admin.WaitForAsync(() => search.Filters.IsStatusVisible && search.QuickFilters.AssignedTo.IsAvailable, "the new filters", ct);

    Border assignees = OpenList(admin, "QuickAssignedToFilter");
    LiveSession.ClickInPopup(Option<CheckBox>(assignees, "Me"));
    await AppliedAsync(admin, ct);
    LiveSession.Expect(search.Results.Count == 1 && search.QuickFilters.AssignedTo.Text == "Assigned to: Me", $"\"Me\" keeps the run's document ({search.Results.Count} results, \"{search.QuickFilters.AssignedTo.Text}\").");
    CloseList(admin, assignees);

    Border dates = OpenList(admin, "QuickDateFilter");
    LiveSession.ClickInPopup(Option<RadioButton>(dates, "Due"));
    LiveSession.ClickInPopup(Option<ToggleButton>(dates, "Overdue"));
    await AppliedAsync(admin, ct);
    LiveSession.Expect(search.Results.Count == 1 && search.QuickFilters.Date.Text == "Due: Overdue", $"The document is overdue ({search.Results.Count} results).");
    LiveSession.Expect(search.Filters.Due.Choices.Single(c => c.Label == "Overdue").Count == 1, "Overdue counts 1.");
    SaveLightAndDark(admin, "work-filters");
    CloseList(admin, dates);
    await search.ClearFiltersCommand.ExecuteAsync(null);
    await AppliedAsync(admin, ct);

    Control row = admin.Find<ListBox>("ResultsList").ContainerFromIndex(0) ?? throw new LiveCheckFailedException("The result row is not shown.");
    admin.Click(row.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ResultStatus"));
    await AppliedAsync(admin, ct);
    LiveSession.Expect(search.QuickFilters.Status.Text == "Status: " + statusName, $"A click on the status filters by it (got '{search.QuickFilters.Status.Text}').");

    // Without the words: only the run's document has this status.
    TextBox box = admin.Find<TextBox>("SearchBox");
    admin.Click(box);
    box.Clear();
    admin.PressKey(Key.Enter, PhysicalKey.Enter);
    await AppliedAsync(admin, ct);
    LiveSession.Expect(search.Results.Count == 1 && search.Results[0].BundleId == upload.BundleId, $"The status alone finds exactly the run's document ({search.Results.Count} results).");
    admin.SaveScreenshot("work-by-status");
    await search.ClearFiltersCommand.ExecuteAsync(null);
    await AppliedAsync(admin, ct);
  }

  // Overdue asks what must be done: a finished document is left out, "Before today" as a range isn't.
  private static async Task FinishedIsNotOverdueAsync(LiveSession admin, LiveUpload upload, Guid settled, CancellationToken ct)
  {
    admin.Note("Step: a finished document isn't overdue.");
    BundleDetails details = await admin.ApiClient.GetBundleDetailsAsync(upload.BundleId, ct);
    await admin.ApiClient.UpdateBundlePropertiesAsync(upload.BundleId, details.PropertiesVersion, BundlePropertiesChange.ForStatus(settled), ct);
    await admin.SearchForAsync(upload, ct);
    await SearchUntilIndexedAsync(admin, upload, r => r.Status?.Id == settled, "the finished status in the index", ct);
    SearchFilters overdue = new() { DocumentNumbers = [upload.DocumentNumber], Due = new DaySelection(DayChoiceNames.Overdue) };
    SearchFilters range = overdue with { Due = new DaySelection(To: Today(admin).AddDays(-1)) };
    LiveSession.Expect((await admin.ApiClient.SearchAsync(string.Empty, overdue, SearchSort.Relevance, 0, 10, ct)).Total == 0, "The finished document isn't overdue.");
    LiveSession.Expect((await admin.ApiClient.SearchAsync(string.Empty, range, SearchSort.Relevance, 0, 10, ct)).Total == 1, "A range of due dates still finds it.");
  }

  // Both typed documents: a status, then no assignee, from the selection bar.
  private static async Task SeveralAsync(LiveSession admin, string runId, LiveUpload first, LiveUpload second, string statusName, Guid status, CancellationToken ct)
  {
    admin.Note("Step: two documents at once.");
    SearchViewModel search = admin.ViewModel.Search;
    string query = first.RunId + " OR " + second.RunId;
    await admin.SearchUntilAsync(query, () => search.Results.Count == 2, "both documents of run " + runId, ct);
    foreach (int index in (int[])[0, 1])
    {
      Control row = admin.Find<ListBox>("ResultsList").ContainerFromIndex(index) ?? throw new LiveCheckFailedException("A result row is not shown.");
      admin.Click(row.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "ResultSelectBox"));
    }

    admin.Click(admin.Find<Button>("BulkStatusButton"));
    await admin.WaitForAsync(() => admin.InPopup<Button>("BulkStatusPopup").Any(b => b.DataContext is StatusChoice c && c.Id == status), "the statuses", ct);
    admin.SaveScreenshot("work-bulk-status");
    LiveSession.ClickInPopup(admin.InPopup<Button>("BulkStatusPopup").Single(b => b.DataContext is StatusChoice c && c.Id == status));
    await admin.WaitForAsync(() => !search.Bulk.IsBusy && search.Results.All(r => r.Status?.Id == status), "both statuses: " + search.Bulk.ErrorText, ct);
    admin.Note("Result: " + search.Bulk.ResultText);

    admin.Click(admin.Find<Button>("BulkAssignButton"));
    await admin.WaitForAsync(() => admin.InPopup<Button>("BulkAssignPopup").Any(b => b.DataContext is AssigneeChoice { Id: null }), "\"Nobody\"", ct);
    LiveSession.ClickInPopup(admin.InPopup<Button>("BulkAssignPopup").Single(b => b.DataContext is AssigneeChoice { Id: null }));
    await admin.WaitForAsync(() => !search.Bulk.IsBusy && search.Results.All(r => r.AssigneeLink is null), "nobody assigned: " + search.Bulk.ErrorText, ct);

    admin.Click(admin.Find<Button>("BulkDueButton"));
    LiveSession.ClickInPopup(admin.InPopup<Button>("BulkDuePopup").Single(b => b.Name == "BulkDueClear"));
    await admin.WaitForAsync(() => !search.Bulk.IsBusy && search.Results.All(r => r.DueText.Length == 0), "no due dates: " + search.Bulk.ErrorText, ct);
    admin.SaveScreenshot("work-bulk-result");
    foreach (LiveUpload upload in (LiveUpload[])[first, second])
    {
      BundleDetails details = await admin.ApiClient.GetBundleDetailsAsync(upload.BundleId, ct);
      LiveSession.Expect(details.Status?.Name == statusName && details.AssignedTo is null && details.DueDate is null, $"The server has document {upload.DocumentNumber} at {statusName}, nobody's, without a due date.");
    }
  }

  private static async Task<Guid> CreateAsync(LiveWitness witness, List<(MetadataListKind Kind, Guid Id)> created, MetadataListKind kind, ListEntryChange entry, CancellationToken ct)
  {
    AdminListEntry made = await witness.ApiClient.CreateAdminListEntryAsync(kind, entry, ct);
    created.Insert(0, (kind, made.Id));
    return made.Id;
  }

  private static Task<LiveUpload> UploadAsync(LiveSession session, LiveWitness witness, string runId, Guid? type, CancellationToken ct) =>
    LiveUpload.CreateAsync(witness.ApiClient, runId, LiveUpload.FileNameFor(runId), LiveUpload.SyntheticPdf(runId), "application/pdf", new UploadChoice(type, []), session.Clock, ct);

  // The index follows a change after a moment; search again until the row has it.
  private static Task SearchUntilIndexedAsync(LiveSession admin, LiveUpload upload, Func<SearchResultItem, bool> has, string what, CancellationToken ct) =>
    admin.SearchUntilAsync(upload.RunId, () => admin.ViewModel.Search.Results.Any(r => r.BundleId == upload.BundleId && has(r)), what, ct);

  private static DateOnly Today(LiveSession admin) => DateOnly.FromDateTime(admin.Clock.GetLocalNow().DateTime);

  private static Border OpenList(LiveSession session, string name)
  {
    Dispatcher.UIThread.RunJobs();
    QuickFilterButton button = session.Find<QuickFilterButton>(name);
    session.Click(button.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Name == "OpenButton"));
    Border list = button.GetLogicalDescendants().OfType<Popup>().Single().Child as Border ?? throw new LiveCheckFailedException($"{name} has no list.");
    LiveSession.Expect(list.IsEffectivelyVisible && TopLevel.GetTopLevel(list) is not null, $"{name} opens its list.");
    return list;
  }

  private static void CloseList(LiveSession session, Border list)
  {
    (TopLevel.GetTopLevel(list) ?? session.Window).KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
    Dispatcher.UIThread.RunJobs();
  }

  private static T Option<T>(Border list, string label)
    where T : ToggleButton
  {
    Dispatcher.UIThread.RunJobs();
    return list.GetVisualDescendants().OfType<T>().FirstOrDefault(c => Equals(c.Content, label) || c.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == label))
      ?? throw new LiveCheckFailedException($"The list has no '{label}'.");
  }

  private static async Task AppliedAsync(LiveSession session, CancellationToken ct)
  {
    SearchViewModel search = session.ViewModel.Search;
    await session.WaitForAsync(() => search.PendingFilterApply.IsCompleted && !search.IsSearching && search.PendingFacets.IsCompleted, "the filter change to search", ct);
    LiveSession.Expect(search.SearchError is null, $"The filtered search succeeded (error: {search.SearchError}).");
  }

  private static void SaveLightAndDark(LiveSession session, string name)
  {
    ThemeVariant? requested = session.Window.RequestedThemeVariant;
    foreach ((ThemeVariant variant, string suffix) in new[] { (ThemeVariant.Light, "-light"), (ThemeVariant.Dark, "-dark") })
    {
      session.Window.RequestedThemeVariant = variant;
      Dispatcher.UIThread.RunJobs();
      session.SaveScreenshot(name + suffix);
    }

    session.Window.RequestedThemeVariant = requested;
    Dispatcher.UIThread.RunJobs();
  }
}