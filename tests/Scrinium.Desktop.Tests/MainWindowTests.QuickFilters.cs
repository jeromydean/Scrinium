using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Documents;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests;

// UI-46: the quick filter row and the values that filter when clicked, driven with real clicks and keys.
public sealed partial class MainWindowTests
{
  private const string DanaPrincipal = "0198a3b4-0000-7000-8000-0000000000e2";

  private static ToggleButton QuickOpen(Window window, string name) => QuickPart<ToggleButton>(window, name, "OpenButton");

  private static string? QuickText(Window window, string name) => QuickPart<TextBlock>(window, name, "ButtonText").Text;

  private static T QuickPart<T>(Window window, string name, string part)
    where T : Control
  {
    Dispatcher.UIThread.RunJobs();
    return Find<QuickFilterButton>(window, name).GetVisualDescendants().OfType<T>().Single(c => c.Name == part);
  }

  // The open list of a quick filter button, which is in its own popup.
  private static Border QuickList(Window window, string name) =>
    (Border)(Find<QuickFilterButton>(window, name).GetLogicalDescendants().OfType<Popup>().Single(p => p.Name == "ListPopup").Child
      ?? throw new InvalidOperationException("The popup has no content."));

  private static T InList<T>(Border list, string label)
    where T : ToggleButton
  {
    Dispatcher.UIThread.RunJobs();
    return list.GetVisualDescendants().OfType<T>().Single(c => Equals(c.Content, label) || c.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == label));
  }

  private static async Task AppliedAsync(MainWindowViewModel viewModel, FakeTimeProvider clock)
  {
    clock.Advance(SearchViewModel.FilterDebounce);
    await viewModel.Search.PendingFilterApply;
    await WaitForAsync(() => !viewModel.Search.IsSearching);
    await viewModel.Search.PendingFacets;
    Dispatcher.UIThread.RunJobs();
  }

  private static void VerifySearched(Mock<IScriniumApiClient> apiClient, System.Linq.Expressions.Expression<Func<SearchFilters, bool>> filters) =>
    apiClient.Verify(
      c => c.SearchAsync(It.IsAny<string>(), It.Is(filters), It.IsAny<SearchSort>(), 0, It.IsAny<int>(), It.IsAny<CancellationToken>()),
      Times.Once);

  private static async Task WithQuickFiltersAsync(SearchFacets facets, Func<MainWindow, MainWindowViewModel, FakeTimeProvider, Mock<IScriniumApiClient>, Task> test)
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerLists(apiClient);
    AnswerFacets(apiClient, facets);
    (MainWindow window, MainWindowViewModel viewModel, FakeTimeProvider clock) = await ShowWithFacetsAsync(apiClient);
    try
    {
      viewModel.Search.Filters.Panel.Dismiss();
      Dispatcher.UIThread.RunJobs();
      await test(window, viewModel, clock, apiClient);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public Task QuickType_ChoiceTicked_SearchesOnceShowsOnTheButtonAndTheListStaysOpen() =>
    WithQuickFiltersAsync(PanelFacets(), async (window, viewModel, clock, apiClient) =>
    {
      Click(window, QuickOpen(window, "QuickTypeFilter"));
      Border list = QuickList(window, "QuickTypeFilter");
      Assert.True(IsOnScreen(list));

      ClickInItsPopup(InList<CheckBox>(list, "Contract"));
      await AppliedAsync(viewModel, clock);

      VerifySearched(apiClient, f => f.DocumentTypeIds.SequenceEqual(new[] { ContractType.Id }));
      Assert.True(IsOnScreen(list));
      Assert.Equal("Type: Contract", QuickText(window, "QuickTypeFilter"));
      Assert.Equal("Type filter, Contract", AutomationProperties.GetName(QuickOpen(window, "QuickTypeFilter")));
      Assert.False(Find<WrapPanel>(window, "FilterChipsRow").IsVisible);
      TopLevel popup = TopLevel.GetTopLevel(list) ?? throw new InvalidOperationException("No popup.");
      ViewCapture.SavePng(window, "quick-filters-light");
      ViewCapture.SavePng(popup, "quick-filters-type-light");
      window.RequestedThemeVariant = ThemeVariant.Dark;
      Dispatcher.UIThread.RunJobs();
      ViewCapture.SavePng(window, "quick-filters-dark");
      ViewCapture.SavePng(popup, "quick-filters-type-dark");

      // The overlay shows the same choice, and a change there shows on the button.
      Click(window, Find<ToggleButton>(window, "QuickMoreButton"));
      Assert.False(IsOnScreen(list));
      CheckBox contract = DocumentTypeCheckBox(window, "Contract");
      Assert.True(contract.IsChecked);
      Click(window, contract);
      Assert.Equal("Type", QuickText(window, "QuickTypeFilter"));
    });

  [AvaloniaTheory]
  [InlineData("QuickTypeFilter", typeof(DocumentTypeFilter))]
  [InlineData("QuickTagsFilter", typeof(TagFilter))]
  [InlineData("QuickDateFilter", typeof(UploadedFilter))]
  [InlineData("QuickUploadedByFilter", typeof(UploaderFilter))]
  public Task QuickButton_ClickedTwice_OpensAndClosesItsList(string name, Type content) =>
    WithQuickFiltersAsync(PanelFacets(), async (window, _, _, _) =>
    {
      Click(window, QuickOpen(window, name));
      Border list = QuickList(window, name);
      Assert.Single(list.GetVisualDescendants(), c => c.GetType() == content);
      await WaitForAsync(() => list.IsKeyboardFocusWithin);
      ViewCapture.SavePng(TopLevel.GetTopLevel(list) ?? window, "quick-list-" + name);

      Click(window, QuickOpen(window, name));
      Assert.False(IsOnScreen(list));
      Assert.False(QuickOpen(window, name).IsChecked);
    });

  [AvaloniaFact]
  public Task QuickTags_KeyboardOnly_OpensTicksAndClosesBackToTheButton() =>
    WithQuickFiltersAsync(PanelFacets(), async (window, viewModel, clock, apiClient) =>
    {
      ToggleButton open = QuickOpen(window, "QuickTagsFilter");
      open.Focus(NavigationMethod.Tab);
      PressKey(window, Key.Space, PhysicalKey.Space);
      Border list = QuickList(window, "QuickTagsFilter");
      await WaitForAsync(() => InList<ToggleButton>(list, "Finance").IsFocused);
      TopLevel popup = TopLevel.GetTopLevel(list) ?? throw new InvalidOperationException("No popup.");

      popup.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
      Assert.True(InList<ToggleButton>(list, "Legal").IsFocused);

      // The new counts move Legal to the front; the focus goes with it.
      AnswerFacets(apiClient, PanelFacets(tags: [new FacetTag(LegalTag.Id, 9), new FacetTag(FinanceTag.Id, 2)]));
      popup.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
      popup.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
      await AppliedAsync(viewModel, clock);
      Assert.Equal(["Legal", "Finance"], viewModel.Search.Filters.TagOptions.Select(o => o.Name));
      await WaitForAsync(() => InList<ToggleButton>(list, "Legal").IsFocused);
      Assert.Equal("Tags: Legal", QuickText(window, "QuickTagsFilter"));

      popup.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
      Dispatcher.UIThread.RunJobs();
      Assert.False(IsOnScreen(list));
      Assert.True(open.IsFocused);
    });

  [AvaloniaFact]
  public Task QuickList_ClickElsewhere_ClosesIt() =>
    WithQuickFiltersAsync(PanelFacets(), (window, viewModel, _, _) =>
    {
      Click(window, QuickOpen(window, "QuickTypeFilter"));
      Assert.True(viewModel.Search.QuickFilters.Type.Panel.IsOpen);

      Click(window, Find<TextBox>(window, "SearchBox"));

      Assert.False(viewModel.Search.QuickFilters.Type.Panel.IsOpen);
      Assert.True(Find<TextBox>(window, "SearchBox").IsFocused);
      return Task.CompletedTask;
    });

  [AvaloniaFact]
  public Task QuickList_AnEarlierSearchViewWasDiscarded_TheFirstClickStillTicks() =>
    WithQuickFiltersAsync(PanelFacets(), (window, viewModel, _, _) =>
    {
      // The search screen as it was before a rebuild: out of the window, but with its data context.
      Window earlier = new() { Content = new QuickFilterRow { DataContext = viewModel }, Width = 900, Height = 200 };
      earlier.Show();
      Dispatcher.UIThread.RunJobs();
      earlier.Content = null;
      Dispatcher.UIThread.RunJobs();
      Click(window, QuickOpen(window, "QuickTypeFilter"));
      Border list = QuickList(window, "QuickTypeFilter");

      ClickInItsPopup(InList<CheckBox>(list, "Contract"));

      Assert.True(IsOnScreen(list));
      Assert.Equal("Type: Contract", QuickText(window, "QuickTypeFilter"));
      earlier.Close();
      return Task.CompletedTask;
    });

  [AvaloniaFact]
  public Task QuickClear_Clicked_EmptiesOnlyThatFilterWithoutOpeningTheList() =>
    WithQuickFiltersAsync(PanelFacets(), async (window, viewModel, clock, apiClient) =>
    {
      viewModel.Search.Filters.TagOptions[0].IsSelected = true;
      viewModel.Search.Filters.DocumentTypeOptions[0].IsSelected = true;
      await AppliedAsync(viewModel, clock);
      Button clear = QuickPart<Button>(window, "QuickTagsFilter", "ClearButton");
      Assert.Equal("Clear the Tags filter", AutomationProperties.GetName(clear));

      Click(window, clear);
      await AppliedAsync(viewModel, clock);

      VerifySearched(apiClient, f => f.TagIds.Count == 0 && f.DocumentTypeIds.Count == 1);
      Assert.False(viewModel.Search.QuickFilters.Tags.Panel.IsOpen);
      Assert.Equal("Tags", QuickText(window, "QuickTagsFilter"));
      Assert.False(clear.IsVisible);
      Assert.Equal("Type: Contract", QuickText(window, "QuickTypeFilter"));
    });

  [AvaloniaFact]
  public Task QuickRow_TooNarrow_LastButtonsGoToMoreAndTheirFiltersShowAsChips() =>
    WithQuickFiltersAsync(PanelFacets(), async (window, viewModel, clock, _) =>
    {
      viewModel.Search.Filters.AddUploaderFilter(DanaPrincipal, "Jordan Lee", isMe: false);
      await AppliedAsync(viewModel, clock);
      QuickFilterRow row = Find<QuickFilterRow>(window, "QuickFilterRow");
      Assert.All(viewModel.Search.QuickFilters.Buttons, b => Assert.True(b.IsShown));
      Assert.Empty(viewModel.Search.FilterChips);
      double height = row.Bounds.Height;

      row.MaxWidth = 330;
      row.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
      Dispatcher.UIThread.RunJobs();

      Assert.False(viewModel.Search.QuickFilters.UploadedBy.IsShown);
      Assert.True(viewModel.Search.QuickFilters.Type.IsShown);
      Assert.False(QuickOpen(window, "QuickUploadedByFilter").IsEffectivelyEnabled);
      Assert.Equal(height, row.Bounds.Height);
      Assert.Contains("Uploaded by: Jordan Lee", TextsIn(Find<ItemsControl>(window, "FilterChips")));
      ToggleButton more = Find<ToggleButton>(window, "QuickMoreButton");
      Assert.True((more.TranslatePoint(new Point(more.Bounds.Width, 0), row)?.X ?? double.MaxValue) <= row.Bounds.Width);
      ViewCapture.SavePng(window, "quick-filters-narrow");

      row.MaxWidth = double.PositiveInfinity;
      Dispatcher.UIThread.RunJobs();
      Assert.True(viewModel.Search.QuickFilters.UploadedBy.IsShown);
      Assert.Empty(viewModel.Search.FilterChips);
    });

  [AvaloniaFact]
  public Task AuthorFind_Typed_NarrowsTheListInTheOverlay() =>
    WithQuickFiltersAsync(
      PanelFacets() with { Authors = Enumerable.Range(1, 10).Select(n => new FacetAuthor($"Author {n:00}", 50 - n)).ToList() },
      async (window, viewModel, clock, apiClient) =>
      {
        Click(window, Find<ToggleButton>(window, "QuickMoreButton"));
        FilterFindBox find = Find<FilterFindBox>(window, "FilterAuthorFind");
        Assert.True(find.IsVisible);
        TextBox box = find.GetVisualDescendants().OfType<TextBox>().Single();
        box.BringIntoView();
        Click(window, box);
        TopLevel popup = TopLevel.GetTopLevel(box) ?? window;

        popup.KeyTextInput("07");
        await viewModel.Search.PendingFacets;
        Dispatcher.UIThread.RunJobs();

        apiClient.Verify(c => c.GetSearchFacetsAsync(It.IsAny<string>(), It.IsAny<SearchFilters>(), new FacetLimits(10, 10, 200), It.IsAny<CancellationToken>()), Times.Once);
        CheckBox author = Find<ItemsControl>(window, "FilterAuthors").GetVisualDescendants().OfType<CheckBox>().Single();
        author.BringIntoView();
        Click(window, author);
        await AppliedAsync(viewModel, clock);
        VerifySearched(apiClient, f => f.AuthorNames.Count == 1 && f.AuthorNames[0] == "Author 07");
        Assert.Contains("Author: Author 07", TextsIn(Find<ItemsControl>(window, "FilterChips")));
      });

  private static SearchHit LinkedHit() => PropertiesHit(10423, "Lease agreement", ContractType) with { FileAuthor = "Alex Morgan" };

  private static Button LinkIn(Control part, string toolTip)
  {
    Dispatcher.UIThread.RunJobs();
    return part.GetVisualDescendants().OfType<Button>().Single(b => Equals(ToolTip.GetTip(b), toolTip));
  }

  [AvaloniaTheory]
  [InlineData(ResultView.List, "Show documents of type Contract")]
  [InlineData(ResultView.List, "Show documents by Alex Morgan")]
  [InlineData(ResultView.Table, "Show documents of type Contract")]
  [InlineData(ResultView.Table, "Show documents by Alex Morgan")]
  public async Task ResultValue_ClickedTwice_FiltersWithoutSelectingOrOpeningTheRow(ResultView view, string toolTip)
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearchWith(apiClient, LinkedHit());
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow(), resultView: view);
    try
    {
      window.Width = 1600;
      await viewModel.SignInCommand.ExecuteAsync(null);
      await WaitForAsync(() => viewModel.Search.Results.Count == 1);
      Button link = LinkIn(ResultIn(window, view == ResultView.Table ? "ResultsTable" : "ResultsList", 0), toolTip);
      Assert.Equal(toolTip, AutomationProperties.GetName(link));
      Point centre = link.TranslatePoint(new Point(link.Bounds.Width / 2, link.Bounds.Height / 2), window) ?? default;
      window.MouseMove(centre);
      Dispatcher.UIThread.RunJobs();
      ViewCapture.SavePng(window, "value-link-hover-" + view);

      Click(window, link);
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      Assert.Null(viewModel.Search.SelectedResult);
      Assert.Empty(viewModel.Documents.Documents);
      Assert.Equal(1, viewModel.Search.Filters.ActiveCount);
      bool isType = toolTip.Contains("type", StringComparison.Ordinal);
      Guid[] types = isType ? [ContractType.Id] : [];
      string[] authors = isType ? [] : ["Alex Morgan"];
      VerifySearched(apiClient, f => f.DocumentTypeIds.SequenceEqual(types) && f.AuthorNames.SequenceEqual(authors));

      // The second click of a double click lands on the same value of the new row.
      DoubleClick(window, LinkIn(ResultIn(window, view == ResultView.Table ? "ResultsTable" : "ResultsList", 0), toolTip));
      Assert.Empty(viewModel.Documents.Documents);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public async Task PreviewValues_Clicked_AddToTheFilters()
  {
    Mock<IScriniumApiClient> apiClient = new();
    SearchHit hit = LinkedHit();
    AnswerSearchWith(apiClient, hit);
    apiClient.Setup(c => c.GetBundleSheetsAsync(hit.BundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleSheets(hit.BundleId, 1, []));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      window.Width = 1600;
      await viewModel.SignInCommand.ExecuteAsync(null);
      foreach (string toolTip in (string[])["Show documents of type Contract", "Show documents by Alex Morgan"])
      {
        await WaitForAsync(() => viewModel.Search.Results.Count == 1 && !viewModel.Search.IsSearching);
        viewModel.Search.SelectedResult = viewModel.Search.Results[0];
        Dispatcher.UIThread.RunJobs();
        ViewCapture.SavePng(window, "value-link-preview");
        Click(window, LinkIn(Find<DetailPartsPanel>(window, "PreviewFactsText"), toolTip));
      }

      await WaitForAsync(() => !viewModel.Search.IsSearching);
      VerifySearched(apiClient, f => f.DocumentTypeIds.Count == 1 && f.AuthorNames.Count == 1);
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaTheory]
  [InlineData("Show documents by Example Author", "Author: Example Author")]
  [InlineData("Show documents uploaded by Dana Smith", null)]
  [InlineData("Show documents of type Contract", null)]
  public async Task DetailsValue_ClickedInAnOpenDocument_ShowsTheSearchFilteredAndKeepsTheDocument(string toolTip, string? chip)
  {
    Mock<IScriniumApiClient> apiClient = new();
    AnswerSearches(apiClient, total: 2, count: 2);
    (Guid bundleId, _) = AnswerInspector(apiClient);
    apiClient.Setup(c => c.GetBundleDetailsAsync(bundleId, It.IsAny<CancellationToken>())).ReturnsAsync(new BundleDetails(
      bundleId, 10423, "Lease agreement", "Lease agreement", new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero), "someone_else", 2,
      [new BundleFile(Guid.NewGuid(), "Lease.pdf", "application/pdf", 2048, 2)], new PageTextCounts(1, 1, 0), new AccessSummary(1, 1, 2, 0),
      DocumentType: new BundleDocumentType(ContractType.Id, ContractType.Name, false), CreatedById: Guid.Parse(DanaPrincipal), CreatedByName: "Dana Smith"));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await viewModel.SignInCommand.ExecuteAsync(null);
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      Button link = LinkIn(Find<InspectorDetailsView>(window, "InspectorDetails"), toolTip);
      link.BringIntoView();
      ViewCapture.SavePng(window, "value-link-details");

      Click(window, link);
      await viewModel.PendingFilterSearch;
      Dispatcher.UIThread.RunJobs();

      Assert.True(viewModel.IsRailSearchActive);
      Assert.Single(viewModel.Documents.Documents);
      Assert.Equal(1, viewModel.Search.Filters.ActiveCount);
      Assert.Equal(chip is null ? [] : [chip], viewModel.Search.FilterChips.Select(c => c.Text));
    }
    finally
    {
      window.Close();
    }
  }

  [AvaloniaFact]
  public Task QuickTags_NoTagOnTheDocumentsFound_ListSaysSo() =>
    WithQuickFiltersAsync(PanelFacets(tags: []), (window, _, _, _) =>
    {
      Click(window, QuickOpen(window, "QuickTagsFilter"));

      TextBlock text = QuickList(window, "QuickTagsFilter").GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "FilterNoFoundTags");
      Assert.True(text.IsEffectivelyVisible);
      Assert.Equal("No tags on these documents.", text.Text);
      return Task.CompletedTask;
    });

  [AvaloniaFact]
  public async Task DetailsValue_VeryLongAuthor_TakesAtMostThreeLines()
  {
    Mock<IScriniumApiClient> apiClient = new();
    string author = string.Join(' ', Enumerable.Repeat("synthetic author", 100));
    (Guid bundleId, _) = AnswerInspector(apiClient);
    apiClient.Setup(c => c.GetBundleMetadataAsync(bundleId, It.IsAny<CancellationToken>()))
      .ReturnsAsync(new BundleMetadata(bundleId, [new FileMetadata(Guid.NewGuid(), "Lease.pdf", [new MetadataPair("title", "Lease agreement"), new MetadataPair("author", author)])]));
    (MainWindow window, MainWindowViewModel viewModel) = Show(apiClient.Object, SignedInFlow());
    try
    {
      await OpenWithInspectorAsync(window, viewModel, bundleId);
      double oneLine = Find<ItemsControl>(window, "MetadataRowsList").GetVisualDescendants().OfType<SelectableTextBlock>().Single(v => v.Text == "Lease agreement").Bounds.Height;

      Assert.InRange(LinkIn(Find<InspectorDetailsView>(window, "InspectorDetails"), "Show documents by " + author).Bounds.Height, oneLine * 2, (oneLine * 3) + 2);
    }
    finally
    {
      window.Close();
    }
  }
}