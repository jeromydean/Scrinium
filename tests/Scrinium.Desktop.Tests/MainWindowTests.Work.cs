using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Viewer;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests;

// WORK-1: status, assignee and dates in the filters, the results, Details, the selection bar and Settings, with real clicks and keys.
public sealed partial class MainWindowTests
{
  private static readonly StatusSummary ReceivedStatus = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000d1"), "Received", null, StatusCategories.New, false);
  private static readonly StatusSummary ReviewStatus = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000d2"), "In review", null, StatusCategories.InProgress, false);
  private static readonly StatusSummary ApprovedStatus = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000d3"), "Approved", null, StatusCategories.Done, false);
  private static readonly StatusSummary PaidStatus = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000d4"), "Paid", null, StatusCategories.Done, false);
  private static readonly DocumentTypeSummary WorkInvoice = InvoiceType with { StatusIds = [ReceivedStatus.Id, ReviewStatus.Id, ApprovedStatus.Id, PaidStatus.Id] };
  private static readonly BundleAssignee JordanAssignee = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000e2"), BundleAccessEntry.UserKind, "Jordan Lee", MayOpen: false);
  private static readonly BundleAssignee ApAssignee = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000e3"), BundleAccessEntry.GroupKind, "Accounts payable", MayOpen: true);

  private static SearchFacets WorkFacets() => PanelFacets() with
  {
    Statuses = [new FacetStatus(ReceivedStatus.Id, 21), new FacetStatus(ReviewStatus.Id, 9), new FacetStatus(ApprovedStatus.Id, 12), new FacetStatus(PaidStatus.Id, 40), new FacetStatus(null, 374)],
    StatusCategories = [new FacetStatusCategory(StatusCategories.New, 21), new FacetStatusCategory(StatusCategories.InProgress, 9), new FacetStatusCategory(StatusCategories.Done, 52)],
    AssignedTo =
    [
      new FacetAssignee(MePrincipal, BundleAccessEntry.UserKind, "Robin Diaz", true, false, 6),
      new FacetAssignee(null, null, null, false, false, 400),
      new FacetAssignee(ApAssignee.Id.ToString(), BundleAccessEntry.GroupKind, ApAssignee.DisplayName, false, true, 18),
      new FacetAssignee(JordanAssignee.Id.ToString(), BundleAccessEntry.UserKind, JordanAssignee.DisplayName, false, false, 32),
    ],
    Due = [new FacetDayChoice(DayChoiceNames.Overdue, 7), new FacetDayChoice(DayChoiceNames.Today, 1), new FacetDayChoice(DayChoiceNames.Next7, 5), new FacetDayChoice(DayChoiceNames.Next30, 11), new FacetDayChoice(DayChoiceNames.None, 380)],
    DocumentDate = [new FacetDayChoice(DayChoiceNames.ThisMonth, 30), new FacetDayChoice(DayChoiceNames.ThisYear, 210)],
    Expires = [new FacetDayChoice(DayChoiceNames.Expired, 2), new FacetDayChoice(DayChoiceNames.Next90, 4)],
  };

  // After AnswerLists: a type with statuses, and values in use so their filters and columns show.
  private static void AnswerWork(Mock<IScriniumApiClient> apiClient)
  {
    AnswerLists(apiClient);
    apiClient.Setup(c => c.GetDocumentTypesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new MetadataList<DocumentTypeSummary>([ContractType, WorkInvoice], "d"));
    apiClient.Setup(c => c.GetStatusesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(new MetadataList<StatusSummary>([ApprovedStatus, ReviewStatus, PaidStatus, ReceivedStatus], "s"));
    apiClient.Setup(c => c.GetUsedFiltersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new UsedFilters(true, true, true, true, true));
    apiClient.Setup(c => c.SearchAssigneesAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid _, string query, int _, CancellationToken _) =>
        new[] { new BundleAssignee(Guid.Parse(MePrincipal), BundleAccessEntry.UserKind, "Robin Diaz", IsMe: true, MayOpen: true), ApAssignee, JordanAssignee }
          .Where(a => a.DisplayName.Contains(query ?? string.Empty, StringComparison.OrdinalIgnoreCase)).ToList());
  }

  private static SearchHit WorkHit(long number, string title, StatusSummary? status, BundleAssignee? assignee = null, DateOnly? due = null) =>
    PropertiesHit(number, title, status is null ? ContractType : InvoiceType, FinanceTag) with
    {
      FileAuthor = "Alex Morgan",
      Status = status is null ? null : new HitStatus(status.Id, status.Name, status.Category),
      AssignedTo = assignee is null ? null : new HitAssignee(assignee.Id, assignee.Kind, assignee.DisplayName),
      DocumentDate = due?.AddDays(-30),
      DueDate = due,
    };

  private static SearchHit[] WorkHits() =>
  [
    WorkHit(1, "Paper supplies", ReceivedStatus, ApAssignee, new DateOnly(2026, 12, 18)),
    WorkHit(2, "Window cleaning", ReviewStatus, JordanAssignee, new DateOnly(2026, 12, 29)),
    WorkHit(3, "Office lease", null),
    WorkHit(4, "Print credits", PaidStatus),
  ];

  private static async Task WithWorkFiltersAsync(Func<MainWindow, MainWindowViewModel, FakeTimeProvider, Mock<IScriniumApiClient>, Task> test)
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerWork(apiClient);
    AnswerFacets(apiClient, WorkFacets());
    (MainWindow window, MainWindowViewModel viewModel, FakeTimeProvider clock) = await ShowWithFacetsAsync(apiClient);
    try
    {
      window.Width = 1500;
      window.Height = 1000;
      viewModel.Search.Filters.Panel.Dismiss();
      await WaitForAsync(() => viewModel.Search.Filters.IsStatusVisible);
      Dispatcher.UIThread.RunJobs();
      await test(window, viewModel, clock, apiClient);
    }
    finally
    {
      window.Close();
    }
  }

  private static async Task WithWorkResultsAsync(ResultView view, Func<MainWindow, MainWindowViewModel, Mock<IScriniumApiClient>, Task> test)
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerWork(apiClient);
    AnswerSearchWith(apiClient, WorkHits());
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), resultView: view);
    try
    {
      window.Width = 1900;
      window.Height = 900;
      await SignInWithListsAsync(viewModel);
      await WaitForAsync(() => viewModel.Search.Results.Count == 4 && viewModel.Search.Filters.IsStatusVisible);
      Dispatcher.UIThread.RunJobs();
      await test(window, viewModel, apiClient);
    }
    finally
    {
      window.Close();
    }
  }

  private static void SaveBothThemes(Window window, string name, Control? popupContent = null)
  {
    foreach (ThemeVariant theme in (ThemeVariant[])[ThemeVariant.Dark, ThemeVariant.Light])
    {
      window.RequestedThemeVariant = theme;
      Dispatcher.UIThread.RunJobs();
      TopLevel target = (popupContent is null ? null : TopLevel.GetTopLevel(popupContent)) ?? window;
      Assert.True(new FileInfo(ViewCapture.SavePng(target, "work-" + name + "-" + theme)).Length > 0);
    }
  }

  private static T InRow<T>(Control row, string name)
    where T : Control
  {
    Dispatcher.UIThread.RunJobs();
    return row.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
  }

  [AvaloniaFact]
  public Task QuickStatus_CategoryTickedThenOneStatusUnticked_SearchesForEach() =>
    WithWorkFiltersAsync(async (window, viewModel, clock, apiClient) =>
    {
      Click(window, QuickOpen(window, "QuickStatusFilter"));
      Border list = QuickList(window, "QuickStatusFilter");
      ClickInItsPopup(InList<CheckBox>(list, "Done"));
      await AppliedAsync(viewModel, clock);
      VerifySearched(apiClient, f => f.StatusCategories.Count == 1 && f.StatusCategories[0] == StatusCategories.Done && f.StatusIds.Count == 0);
      Assert.Equal("Status: Done", QuickText(window, "QuickStatusFilter"));

      ToggleButton expander = list.GetVisualDescendants().OfType<ToggleButton>()
        .Single(b => b.Name == "StatusCategoryExpander" && b.DataContext is StatusCategoryOption { Category: StatusCategories.Done });
      ClickInItsPopup(expander);
      SaveBothThemes(window, "quick-status", list);
      ClickInItsPopup(InList<CheckBox>(list, "Paid"));
      await AppliedAsync(viewModel, clock);

      VerifySearched(apiClient, f => f.StatusCategories.Count == 0 && f.StatusIds.SequenceEqual(new[] { ApprovedStatus.Id }));
      Assert.Null(InList<CheckBox>(list, "Done").IsChecked);
      Assert.True(IsOnScreen(list));
      Assert.Equal("Status: Approved", QuickText(window, "QuickStatusFilter"));
    });

  [AvaloniaFact]
  public Task QuickAssignedTo_MeTicked_SearchesForMe() =>
    WithWorkFiltersAsync(async (window, viewModel, clock, apiClient) =>
    {
      Click(window, QuickOpen(window, "QuickAssignedToFilter"));
      Border list = QuickList(window, "QuickAssignedToFilter");
      Assert.Equal(["Me", "Unassigned", "Accounts payable", "Jordan Lee"], viewModel.Search.Filters.AssignedTo.Options.Select(o => o.Label));
      SaveBothThemes(window, "quick-assigned", list);

      ClickInItsPopup(InList<CheckBox>(list, "Me"));
      await AppliedAsync(viewModel, clock);

      VerifySearched(apiClient, f => f.AssignedTo.Count == 1 && f.AssignedTo[0] == MePrincipal);
      Assert.Equal("Assigned to: Me", QuickText(window, "QuickAssignedToFilter"));
    });

  [AvaloniaFact]
  public Task QuickDate_DueThenOverdueClicked_SearchesAndNamesTheDate() =>
    WithWorkFiltersAsync(async (window, viewModel, clock, apiClient) =>
    {
      Click(window, QuickOpen(window, "QuickDateFilter"));
      Border list = QuickList(window, "QuickDateFilter");
      Assert.Single(list.GetVisualDescendants().OfType<UploadedFilter>(), c => c.IsEffectivelyVisible);
      ViewCapture.SavePng(TopLevel.GetTopLevel(list) ?? window, "work-quick-date-uploaded");

      ClickInItsPopup(InList<RadioButton>(list, "Due"));
      Assert.DoesNotContain(list.GetVisualDescendants().OfType<UploadedFilter>(), c => c.IsEffectivelyVisible);
      SaveBothThemes(window, "quick-date-due", list);
      ClickInItsPopup(InList<ToggleButton>(list, "Overdue"));
      await AppliedAsync(viewModel, clock);

      VerifySearched(apiClient, f => f.Due.Choice == DayChoiceNames.Overdue);
      Assert.Equal("Due: Overdue", QuickText(window, "QuickDateFilter"));
      ViewCapture.SavePng(window, "work-quick-row");
    });

  [AvaloniaFact]
  public Task FilterPanel_WorkSections_ShowCountsAndFilter() =>
    WithWorkFiltersAsync(async (window, viewModel, clock, apiClient) =>
    {
      Click(window, Find<ToggleButton>(window, "QuickMoreButton"));
      foreach (string name in (string[])["FilterStatusSection", "FilterAssignedToSection", "FilterDocumentDateSection", "FilterDueSection", "FilterExpiresSection"])
      {
        Assert.True(IsShown(window, name), name);
      }

      SaveBothThemes(window, "filter-panel");
      ToggleButton expired = Find<Control>(window, "FilterExpiresSection").GetVisualDescendants().OfType<ToggleButton>()
        .Single(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Expired"));
      expired.BringIntoView();
      Dispatcher.UIThread.RunJobs();
      ViewCapture.SavePng(window, "work-filter-panel-dates");
      Click(window, expired);
      await AppliedAsync(viewModel, clock);

      VerifySearched(apiClient, f => f.Expires.Choice == DayChoiceNames.Expired);
      Assert.Equal("Expires: Expired", QuickText(window, "QuickDateFilter"));
    });

  [AvaloniaFact]
  public Task QuickRow_NothingUsesTheNewValues_HasNoStatusOrAssigneeButton() =>
    WithQuickFiltersAsync(PanelFacets(), (window, _, _, _) =>
    {
      Dispatcher.UIThread.RunJobs();
      Assert.False(Find<QuickFilterButton>(window, "QuickStatusFilter").IsVisible);
      Assert.False(Find<QuickFilterButton>(window, "QuickAssignedToFilter").IsVisible);
      Click(window, QuickOpen(window, "QuickDateFilter"));
      Assert.False(QuickPartInList<ItemsControl>(window, "QuickDateFilter", "DateChoices").IsVisible);
      return Task.CompletedTask;
    });

  private static T QuickPartInList<T>(Window window, string button, string name)
    where T : Control => QuickList(window, button).GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

  [AvaloniaTheory]
  [InlineData(ResultView.List)]
  [InlineData(ResultView.Table)]
  [InlineData(ResultView.Grid)]
  public Task ResultStatus_Clicked_FiltersByItWithoutOpeningTheDocument(ResultView view) =>
    WithWorkResultsAsync(view, async (window, viewModel, apiClient) =>
    {
      SaveBothThemes(window, "results-" + view);
      (string list, string part) = view switch
      {
        ResultView.Table => ("ResultsTable", "TableStatus"),
        ResultView.Grid => ("ResultsGrid", "TileStatus"),
        _ => ("ResultsList", "ResultStatus"),
      };
      Assert.False(InRow<Button>(ResultIn(window, list, 2), part).IsEffectivelyVisible);

      Click(window, InRow<Button>(ResultIn(window, list, 1), part));
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      VerifySearched(apiClient, f => f.StatusIds.SequenceEqual(new[] { ReviewStatus.Id }));
      Assert.Empty(viewModel.Documents.Documents);
    });

  [AvaloniaFact]
  public Task ResultsTable_WorkColumns_ShowAndGiveWayOneByOneWhenNarrow() =>
    WithWorkResultsAsync(ResultView.Table, (window, _, _) =>
    {
      string[] headers = ["StatusHeader", "AssignedToHeader", "SortByDueHeader", "SortByDocumentDateHeader"];
      Assert.All(headers, h => Assert.True(IsShown(window, h), h));
      Assert.Equal("Accounts payable", InRow<TextBlock>(ResultIn(window, "ResultsTable", 0), "TableAssigneeCell").Text);
      Assert.False(string.IsNullOrEmpty(InRow<TextBlock>(ResultIn(window, "ResultsTable", 0), "TableDueCell").Text));

      List<int> shown = [];
      foreach (double width in (double[])[1900, 1500, 1300, 1150, 1024])
      {
        window.Width = width;
        Dispatcher.UIThread.RunJobs();
        Dispatcher.UIThread.RunJobs();
        shown.Add(headers.Count(h => IsShown(window, h)));
        ViewCapture.SavePng(window, "work-table-" + width);
      }

      Assert.Equal(shown.OrderDescending(), shown);
      Assert.True(shown[^1] < 4, string.Join(',', shown));
      return Task.CompletedTask;
    });

  [AvaloniaFact]
  public Task ResultKeys_StatusTypedAndUndone_NeedsNoMouse() =>
    WithWorkResultsAsync(ResultView.List, async (window, viewModel, apiClient) =>
    {
      apiClient.Setup(c => c.ChangePropertiesAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
        .ReturnsAsync((IReadOnlyList<Guid> ids, BundlePropertiesChange _, CancellationToken _) =>
          new BulkPropertiesAnswer(ids.Select(id => new BulkPropertiesResult(id, BulkOutcome.Changed, BundlePropertiesChange.ForStatus(ReceivedStatus.Id), null)).ToList(), 0));
      ClickNearLeft(window, ResultRow(window, 0));

      PressKey(window, Key.S, PhysicalKey.S);
      Popup popup = Find<Popup>(window, "BulkStatusPopup");
      await WaitForAsync(() => popup.IsOpen && PopupDescendant<TextBox>(popup, "BulkStatusFilterBox").IsFocused);
      Assert.Same(ResultRow(window, 0), popup.PlacementTarget);
      SaveBothThemes(window, "key-status-picker");
      window.KeyTextInput("app");
      PressKey(window, Key.Enter, PhysicalKey.Enter);
      await WaitForAsync(() => viewModel.Search.Results[0].Status?.Name == "Approved");
      Assert.False(popup.IsOpen);
      Assert.True(ResultRow(window, 0).IsKeyboardFocusWithin);
      ViewCapture.SavePng(window, "work-key-status-set");

      PressKey(window, Key.Z, PhysicalKey.Z, RawInputModifiers.Control);
      await WaitForAsync(() => viewModel.Search.Results[0].Status?.Name == "Received");

      // The third document's type has no statuses.
      PressKey(window, Key.Down, PhysicalKey.ArrowDown);
      PressKey(window, Key.Down, PhysicalKey.ArrowDown);
      PressKey(window, Key.S, PhysicalKey.S);
      await WaitForAsync(() => viewModel.Search.Bulk.ErrorText is not null);
      Assert.Equal(BulkEditViewModel.NoStatusesText, viewModel.Search.Bulk.ErrorText);
      Assert.False(popup.IsOpen);
      ViewCapture.SavePng(window, "work-key-status-none");
    });

  [AvaloniaFact]
  public Task SelectionBar_StatusAssignAndDue_ChangeTheSelectedDocuments() =>
    WithWorkResultsAsync(ResultView.List, async (window, viewModel, apiClient) =>
    {
      apiClient.Setup(c => c.ChangePropertiesAsync(It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
        .ReturnsAsync((IReadOnlyList<Guid> ids, BundlePropertiesChange change, CancellationToken _) =>
          new BulkPropertiesAnswer(ids.Select(id => new BulkPropertiesResult(id, BulkOutcome.Changed, change, null)).ToList(), change.AssignedToId == JordanAssignee.Id ? 1 : 0));
      Click(window, SelectBox(window, 0));
      Click(window, SelectBox(window, 1));

      Click(window, Find<Button>(window, "BulkStatusButton"));
      Popup statuses = Find<Popup>(window, "BulkStatusPopup");
      await WaitForAsync(() => statuses.IsOpen && PopupButtons(statuses).Count == 5);
      SaveBothThemes(window, "bulk-status");
      ClickInItsPopup(PopupButtons(statuses).Single(b => b.DataContext is StatusChoice { Name: "Paid" }));
      await WaitForAsync(() => viewModel.Search.Results.Take(2).All(r => r.Status?.Name == "Paid"));

      Click(window, Find<Button>(window, "BulkAssignButton"));
      Popup assign = Find<Popup>(window, "BulkAssignPopup");
      await WaitForAsync(() => assign.IsOpen && PopupButtons(assign).Any(b => b.DataContext is AssigneeChoice { Name: "Jordan Lee" }));
      SaveBothThemes(window, "bulk-assign");
      ClickInItsPopup(PopupButtons(assign).Single(b => b.DataContext is AssigneeChoice { Name: "Jordan Lee" }));
      await WaitForAsync(() => viewModel.Search.Results[0].AssigneeLink?.Text == "Jordan Lee");
      Assert.Contains("may not be able to open 1 document", viewModel.Search.Bulk.ResultText, StringComparison.Ordinal);

      Click(window, Find<Button>(window, "BulkDueButton"));
      Popup due = Find<Popup>(window, "BulkDuePopup");
      await WaitForAsync(() => due.IsOpen);
      PopupDescendant<CalendarDatePicker>(due, "BulkDuePicker").SelectedDate = new DateTime(2027, 1, 15);
      SaveBothThemes(window, "bulk-due");
      ClickInItsPopup(PopupDescendant<Button>(due, "BulkDueSet"));
      await WaitForAsync(() => !due.IsOpen);

      apiClient.Verify(c => c.ChangePropertiesAsync(It.Is<IReadOnlyList<Guid>>(i => i.Count == 2), BundlePropertiesChange.ForDueDate(new DateOnly(2027, 1, 15)), It.IsAny<CancellationToken>()), Times.Once);
      ViewCapture.SavePng(window, "work-bulk-result");
    });

  private static BundleDetails WorkDetails(Guid bundleId, bool canEdit = true, bool canManage = false) => new(
    bundleId, 10423, "Lease agreement", "Lease agreement", new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero), BundleDetails.CreatedByYou, 2,
    [new BundleFile(Guid.NewGuid(), "Lease.pdf", "application/pdf", 2048, 2)], new PageTextCounts(1, 1, 0), new AccessSummary(1, 1, 2, 0),
    CanManageAccess: canManage,
    Title: "Lease agreement",
    DocumentType: new BundleDocumentType(WorkInvoice.Id, "Invoice", false),
    Tags: [new BundleTag(FinanceTagId, "Finance", "teal", false, CanRemove: canEdit)],
    CanEdit: canEdit,
    Status: new BundleStatus(ReceivedStatus.Id, "Received", StatusCategories.New, Since: new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero)));

  // The API's side of one document's values: a save changes them and answers with the next version.
  private static void AnswerWorkSaves(Mock<IScriniumApiClient> apiClient, BundleDetails details)
  {
    BundleProperties current = new(1, details.Title, details.DocumentType, null, null, details.Status, details.AssignedTo, details.DocumentDate, details.DueDate, details.ExpiresDate);
    apiClient.Setup(c => c.UpdateBundlePropertiesAsync(details.BundleId, It.IsAny<long>(), It.IsAny<BundlePropertiesChange>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync((Guid _, long _, BundlePropertiesChange change, CancellationToken _) =>
      {
        StatusSummary? status = new[] { ReceivedStatus, ReviewStatus, ApprovedStatus, PaidStatus }.FirstOrDefault(s => s.Id == change.StatusId);
        current = current with
        {
          PropertiesVersion = current.PropertiesVersion + 1,
          PropertiesChangedAt = TheirChangeAt,
          PropertiesChangedBy = BundleDetails.CreatedByYou,
          Status = change.SetsStatus ? status is null ? null : new BundleStatus(status.Id, status.Name, status.Category, Since: TheirChangeAt) : current.Status,
          AssignedTo = change.SetsAssignedTo ? new[] { ApAssignee, JordanAssignee }.FirstOrDefault(a => a.Id == change.AssignedToId) : current.AssignedTo,
          DocumentDate = change.SetsDocumentDate ? change.DocumentDate : current.DocumentDate,
          DueDate = change.SetsDueDate ? change.DueDate : current.DueDate,
          ExpiresDate = change.SetsExpiresDate ? change.ExpiresDate : current.ExpiresDate,
        };
        return new BundlePropertiesSave(current, false);
      });
  }

  private static async Task WithWorkDetailsAsync(Func<Guid, BundleDetails> details, Func<MainWindow, MainWindowViewModel, Mock<IScriniumApiClient>, Guid, Task> test)
  {
    Mock<IScriniumApiClient> apiClient = new();
    (Guid bundleId, _) = AnswerInspector(apiClient);
    AnswerWork(apiClient);
    BundleDetails shown = details(bundleId);
    apiClient.Setup(c => c.GetBundleDetailsAsync(bundleId, It.IsAny<CancellationToken>())).ReturnsAsync(shown);
    AnswerWorkSaves(apiClient, shown);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      window.Width = 1500;
      window.Height = 1000;
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      await test(window, viewModel, apiClient, bundleId);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData(false)]
  [InlineData(true)]
  public Task DetailsStatus_PickedByClickOrKey_SavesAndUndoes(bool byKey) =>
    WithWorkDetailsAsync(id => WorkDetails(id), async (window, _, apiClient, bundleId) =>
    {
      Assert.True(IsShown(window, "StatusRow"));
      Assert.True(IsShown(window, "AssigneeRow"));
      Popup popup = Find<Popup>(window, "StatusPopup");
      if (byKey)
      {
        PressKey(window, Key.S, PhysicalKey.S);
        await WaitForAsync(() => popup.IsOpen && PopupDescendant<TextBox>(popup, "StatusFilterBox").IsFocused);
        SaveBothThemes(window, "details-status-picker");
        window.KeyTextInput("rev");
        PressKey(window, Key.Enter, PhysicalKey.Enter);
      }
      else
      {
        Click(window, Find<Button>(window, "StatusPickerButton"));
        await WaitForAsync(() => popup.IsOpen);
        ClickInItsPopup(PopupButtons(popup).Single(b => b.DataContext is StatusChoice { Name: "In review" }));
      }

      await WaitForAsync(() => IsShown(window, "StatusSavedNotice"));
      Assert.False(popup.IsOpen);
      Assert.Equal("In review", Find<StatusChip>(window, "StatusLabel").Text);
      apiClient.Verify(c => c.UpdateBundlePropertiesAsync(bundleId, 1, BundlePropertiesChange.ForStatus(ReviewStatus.Id), It.IsAny<CancellationToken>()), Times.Once);

      Click(window, Find<Button>(window, "StatusUndoButton"));
      await WaitForAsync(() => Find<StatusChip>(window, "StatusLabel").Text == "Received");
    });

  [AvaloniaFact]
  public Task DocumentKeys_StatusPressedInThePage_OpensThePicker() =>
    WithWorkDetailsAsync(id => WorkDetails(id), async (window, _, _, _) =>
    {
      Find<PdfPageView>(window, "PageView").ReceiveMessage("key:S");

      Popup popup = Find<Popup>(window, "StatusPopup");
      await WaitForAsync(() => popup.IsOpen && PopupDescendant<TextBox>(popup, "StatusFilterBox").IsFocused);
      PressKey(window, Key.Escape, PhysicalKey.Escape);
      Assert.False(popup.IsOpen);
    });

  [AvaloniaTheory]
  [InlineData(false)]
  [InlineData(true)]
  public Task DetailsAssignee_WhoCantOpenIt_WarnsAndOffersTheWayOut(bool canManage) =>
    WithWorkDetailsAsync(id => WorkDetails(id, canManage: canManage), async (window, _, apiClient, bundleId) =>
    {
      Click(window, Find<Button>(window, "AssigneePickerButton"));
      Popup popup = Find<Popup>(window, "AssigneePopup");
      await WaitForAsync(() => popup.IsOpen && PopupDescendant<TextBox>(popup, "AssigneeFilterBox").IsFocused && PopupButtons(popup).Count >= 3);
      SaveBothThemes(window, "details-assignee-picker");
      ClickInItsPopup(PopupButtons(popup).Single(b => b.DataContext is AssigneeChoice { Name: "Jordan Lee" }));
      await WaitForAsync(() => Find<TextBlock>(window, "AssigneeText").Text == "Jordan Lee");

      Assert.True(IsShown(window, "AssigneeWarningPanel"));
      Assert.Equal(canManage, IsShown(window, "GiveAccessButton"));
      Assert.Equal(!canManage, IsShown(window, "AskManagerText"));
      SaveBothThemes(window, "details-assignee-warning-" + (canManage ? "manage" : "write"));

      if (canManage)
      {
        Click(window, Find<Button>(window, "GiveAccessButton"));
        await WaitForAsync(() => !IsShown(window, "AssigneeWarningPanel"));
        apiClient.Verify(c => c.UpdateBundleAccessAsync(
          bundleId, It.Is<IReadOnlyList<AccessChange>>(e => e.Single() == new AccessChange(JordanAssignee.Id, AccessLevels.Write)), It.Is<IReadOnlyList<Guid>>(r => r.Count == 0), It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
      }
    });

  [AvaloniaFact]
  public Task DetailsAddDay_DueChosenAndTyped_SavesClearsAndUndoes() =>
    WithWorkDetailsAsync(id => WorkDetails(id), async (window, _, apiClient, bundleId) =>
    {
      Assert.DoesNotContain(window.GetVisualDescendants().OfType<CalendarDatePicker>(), p => p.Name == "DayPicker" && p.IsEffectivelyVisible);
      Click(window, Find<Button>(window, "AddRowButton"));
      Popup popup = Find<Popup>(window, "AddRowPopup");
      await WaitForAsync(() => popup.IsOpen);
      Assert.DoesNotContain(PopupButtons(popup), b => b.Name == "AddAssigneeButton" && b.IsVisible);
      SaveBothThemes(window, "details-add");
      ClickInItsPopup(PopupButtons(popup).Single(b => b.Name == "AddDayButton" && b.DataContext is DocumentDayItem { Label: "Due date" }));
      Assert.False(popup.IsOpen);
      CalendarDatePicker picker = window.GetVisualDescendants().OfType<CalendarDatePicker>().Single(p => p.Name == "DayPicker" && p.IsEffectivelyVisible);
      picker.SelectedDate = new DateTime(2026, 12, 31);
      await WaitForAsync(() => apiClient.Invocations.Count(i => i.Method.Name == nameof(IScriniumApiClient.UpdateBundlePropertiesAsync)) == 1);
      SaveBothThemes(window, "details-due");

      apiClient.Verify(c => c.UpdateBundlePropertiesAsync(bundleId, 1, BundlePropertiesChange.ForDueDate(new DateOnly(2026, 12, 31)), It.IsAny<CancellationToken>()), Times.Once);
      Click(window, window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "DayClearButton" && b.IsEffectivelyVisible));
      await WaitForAsync(() => apiClient.Invocations.Count(i => i.Method.Name == nameof(IScriniumApiClient.UpdateBundlePropertiesAsync)) == 2);
      apiClient.Verify(c => c.UpdateBundlePropertiesAsync(bundleId, 2, BundlePropertiesChange.ForDueDate(null), It.IsAny<CancellationToken>()), Times.Once);

      Click(window, window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "DayUndoButton" && b.IsEffectivelyVisible));
      await WaitForAsync(() => picker.SelectedDate == new DateTime(2026, 12, 31));
    });

  [AvaloniaFact]
  public Task Details_ReadOnly_ShowsTheValuesButOffersNoChange() =>
    WithWorkDetailsAsync(id => WorkDetails(id, canEdit: false) with { AssignedTo = JordanAssignee with { MayOpen = null }, DueDate = new DateOnly(2026, 12, 31) }, (window, _, _, _) =>
    {
      Assert.False(Find<Button>(window, "StatusPickerButton").IsEffectivelyEnabled);
      Assert.False(Find<Button>(window, "AssigneePickerButton").IsEffectivelyEnabled);
      Assert.False(IsShown(window, "AddRowButton"));
      Assert.False(IsShown(window, "AssigneeWarningPanel"));
      Assert.False(IsShown(window, "DayPicker"));
      Assert.Contains("31 Dec 2026", ShownTextsIn(Find<ItemsControl>(window, "DayRows")));
      SaveBothThemes(window, "details-read-only");
      return Task.CompletedTask;
    });

  private static readonly AdminListEntry ReceivedEntry = new(ReceivedStatus.Id, "Received", null, "Nobody looked yet", false, 21, ListCreated, "admin", StatusCategories.New, null, 2);
  private static readonly AdminListEntry ApprovedEntry = new(ApprovedStatus.Id, "Approved", null, null, false, 0, ListCreated, "admin", StatusCategories.Done, null, 1);
  private static readonly AdminListEntry SignedEntry = new(Guid.Parse("0198a3b4-0000-7000-8000-0000000000d9"), "Signed", null, null, false, 0, ListCreated, "admin", StatusCategories.Done);

  private static Mock<IScriniumApiClient> StatusAdminApi()
  {
    Mock<IScriniumApiClient> apiClient = ListAdminApi(UserProfile.MetadataManage);
    apiClient.Setup(c => c.GetAdminListAsync(MetadataListKind.Statuses, It.IsAny<CancellationToken>())).ReturnsAsync([ApprovedEntry, ReceivedEntry, SignedEntry]);
    apiClient.Setup(c => c.GetAdminListAsync(MetadataListKind.DocumentTypes, It.IsAny<CancellationToken>()))
      .ReturnsAsync([ContractEntry with { StatusIds = [ReceivedStatus.Id, ApprovedStatus.Id] }]);
    apiClient.Setup(c => c.GetStatusesAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new MetadataList<StatusSummary>(
      [ApprovedStatus, ReceivedStatus, new StatusSummary(SignedEntry.Id, "Signed", null, StatusCategories.Done, false)], "s"));
    return apiClient;
  }

  [AvaloniaFact]
  public async Task StatusesPage_NewStatusWithACategory_CreatesItAndAUsedOneCantBeDeleted()
  {
    Mock<IScriniumApiClient> apiClient = StatusAdminApi();
    apiClient.Setup(c => c.CreateAdminListEntryAsync(MetadataListKind.Statuses, It.IsAny<ListEntryChange>(), It.IsAny<CancellationToken>())).ReturnsAsync(SignedEntry);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    window.Width = 1440;
    window.Height = 900;
    try
    {
      await OpenTagsAsync(window, viewModel);
      Click(window, Find<Button>(window, "NavStatuses"));
      await WaitForAsync(() => Find<ItemsControl>(window, "StatusRows").ItemCount == 3);

      Click(window, Find<ItemsControl>(window, "StatusRows").GetVisualDescendants().OfType<Button>().Single(b => b.DataContext is MetadataListRow { Name: "Approved" }));
      Assert.False(Find<Button>(window, "StatusDeleteButton").IsEffectivelyEnabled);
      SaveBothThemes(window, "settings-statuses");

      Click(window, Find<Button>(window, "NewStatusButton"));
      TypeInto(window, Find<TextBox>(window, "StatusNameBox"), "Signed");
      ComboBox category = Find<ComboBox>(window, "StatusCategoryBox");
      Click(window, category);
      Assert.True(category.IsDropDownOpen);
      ViewCapture.SavePng(window, "work-settings-status-categories");
      category.IsDropDownOpen = false;
      category.SelectedItem = category.Items.OfType<StatusCategoryChoice>().Single(c => c.Category == StatusCategories.Done);
      Click(window, Find<Button>(window, "StatusSaveButton"));
      await WaitForAsync(() => !Find<Control>(window, "StatusEditor").IsVisible);

      apiClient.Verify(c => c.CreateAdminListEntryAsync(MetadataListKind.Statuses, It.Is<ListEntryChange>(e => e.Name == "Signed" && e.Category == StatusCategories.Done), It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task DocumentTypesPage_StatusesAddedMovedAndRemoved_SavesTheOrder()
  {
    Mock<IScriniumApiClient> apiClient = StatusAdminApi();
    apiClient.Setup(c => c.ChangeAdminListEntryAsync(MetadataListKind.DocumentTypes, ContractEntry.Id, It.IsAny<ListEntryChange>(), It.IsAny<CancellationToken>())).ReturnsAsync(ContractEntry);
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    window.Width = 1440;
    window.Height = 900;
    try
    {
      await OpenTagsAsync(window, viewModel);
      Click(window, Find<Button>(window, "NavDocumentTypes"));
      await WaitForAsync(() => Find<ItemsControl>(window, "TypeRows").ItemCount == 1);
      Click(window, Find<ItemsControl>(window, "TypeRows").GetVisualDescendants().OfType<Button>().Single(b => b.Name == "TypeRow"));
      ItemsControl statuses = Find<ItemsControl>(window, "TypeStatuses");
      await WaitForAsync(() => statuses.ItemCount == 2);

      Button add = Find<Button>(window, "TypeStatusAddButton");
      Click(window, add);
      ItemsControl choices = (add.Flyout as Flyout)?.Content is ScrollViewer { Content: ItemsControl list } ? list : throw new InvalidOperationException("No list.");
      Dispatcher.UIThread.RunJobs();
      ViewCapture.SavePng(window, "work-settings-type-status-list");
      ClickInItsPopup(choices.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext is StatusSummary { Name: "Signed" }));
      await WaitForAsync(() => statuses.ItemCount == 3);
      Assert.False(add.IsVisible);
      add.Flyout?.Hide();
      Button Part(string name, string status) => statuses.GetVisualDescendants().OfType<Button>()
        .Single(b => b.Name == name && b.DataContext is TypeStatusItem item && item.Status.Name == status);
      Dispatcher.UIThread.RunJobs();
      Assert.False(Part("TypeStatusDown", "Signed").IsEffectivelyEnabled);
      SaveBothThemes(window, "settings-type-statuses");
      Click(window, Part("TypeStatusUp", "Signed"));
      Click(window, Part("TypeStatusRemove", "Received"));
      Click(window, Find<Button>(window, "TypeSaveButton"));
      await WaitForAsync(() => !Find<Control>(window, "TypeEditor").IsVisible);

      apiClient.Verify(c => c.ChangeAdminListEntryAsync(
        MetadataListKind.DocumentTypes, ContractEntry.Id, It.Is<ListEntryChange>(e => (e.StatusIds ?? Array.Empty<Guid>()).SequenceEqual(new[] { SignedEntry.Id, ApprovedStatus.Id })), It.IsAny<CancellationToken>()), Times.Once);
    }
    finally
    {
      window.Close();
    }
  }
}