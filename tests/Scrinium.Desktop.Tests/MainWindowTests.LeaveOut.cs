using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Moq;
using Scrinium.Client;
using Scrinium.Client.Api;
using Scrinium.Client.Uploads;
using Scrinium.Client.ViewModels;
using Scrinium.Desktop.Views;
using Scrinium.Desktop.Views.Documents;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests;

// SEARCH-23: leaving values out in the lists and from the results, the tags' All / Any switch and "No tags", with real clicks and keys.
public sealed partial class MainWindowTests
{
  private static SearchFacets LeaveOutFacets() => WorkFacets() with { Untagged = 8 };

  // The row or chip of an option, in the overlay or in a quick list.
  private static FilterOptionControl OptionIn(Control list, string label)
  {
    Dispatcher.UIThread.RunJobs();
    return list.GetVisualDescendants().OfType<FilterOptionControl>().Single(o => o.IsEffectivelyVisible && o.DataContext is IFilterRow row && row.Label == label);
  }

  private static ToggleButton BoxOf(FilterOptionControl option) => option.GetVisualDescendants().OfType<ToggleButton>().First();

  private static Button LeaveOutOf(FilterOptionControl option) => option.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "LeaveOutButton");

  private static void MoveTo(Control control)
  {
    Dispatcher.UIThread.RunJobs();
    TopLevel top = TopLevel.GetTopLevel(control) ?? throw new InvalidOperationException("Not shown.");
    top.MouseMove(control.TranslatePoint(new Point(6, control.Bounds.Height / 2), top) ?? default);
    Dispatcher.UIThread.RunJobs();
  }

  // A real minus key on the option, which has the focus.
  private static void PressMinus(FilterOptionControl option, PhysicalKey key = PhysicalKey.Minus)
  {
    BoxOf(option).Focus(NavigationMethod.Tab);
    TopLevel top = TopLevel.GetTopLevel(option) ?? throw new InvalidOperationException("Not shown.");
    top.KeyPressQwerty(key, RawInputModifiers.None);
    top.KeyReleaseQwerty(key, RawInputModifiers.None);
    Dispatcher.UIThread.RunJobs();
  }

  // Leaves an option out with its button, turns it off with a click on the box, and does both again with the minus keys.
  private static async Task LeaveOutAndBackAsync(Control list, string label, string words, SearchFilterKind kind, MainWindowViewModel viewModel, Microsoft.Extensions.Time.Testing.FakeTimeProvider clock, Mock<IScriniumApiClient> apiClient)
  {
    string? Words() => SearchFilterChips.For(viewModel.Search.Filters).SingleOrDefault(c => c.Kind == kind)?.Text;
    int Searches() => apiClient.Invocations.Count(i => i.Method.Name == nameof(IScriniumApiClient.SearchAsync));

    FilterOptionControl option = OptionIn(list, label);
    option.BringIntoView();
    Size size = option.Bounds.Size;
    Assert.False(LeaveOutOf(option).IsVisible);
    MoveTo(option);
    Assert.True(LeaveOutOf(option).IsVisible);
    Assert.False(LeaveOutOf(option).Focusable);
    Assert.Equal(size, option.Bounds.Size);

    int before = Searches();
    ClickInItsPopup(LeaveOutOf(option));
    Assert.Equal(words, Words());
    await AppliedAsync(viewModel, clock);
    Assert.Equal(before + 1, Searches());

    option = OptionIn(list, label);
    ToggleButton box = BoxOf(option);
    Assert.False(box.IsChecked);
    Assert.StartsWith(label + ", left out, ", AutomationProperties.GetName(box), StringComparison.Ordinal);
    Assert.Equal(FilterWords.MinusKeyUndoHelp, AutomationProperties.GetHelpText(box));
    Assert.Contains(option.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == label && t.TextDecorations is { Count: > 0 });

    // A click on a left-out option turns it off; it doesn't pick it, not even in the box itself.
    ClickInItsPopup(box);
    Assert.Null(Words());
    Assert.False(box.IsChecked);
    Assert.Equal(FilterWords.MinusKeyHelp, AutomationProperties.GetHelpText(box));
    await AppliedAsync(viewModel, clock);

    PressMinus(OptionIn(list, label));
    Assert.Equal(words, Words());
    await AppliedAsync(viewModel, clock);
    PressMinus(OptionIn(list, label), PhysicalKey.NumPadSubtract);
    Assert.Null(Words());
    await AppliedAsync(viewModel, clock);
  }

  private static async Task WithLeaveOutAsync(Func<MainWindow, MainWindowViewModel, Microsoft.Extensions.Time.Testing.FakeTimeProvider, Mock<IScriniumApiClient>, Task> test)
  {
    await WithWorkFiltersAsync(async (window, viewModel, clock, apiClient) =>
    {
      AnswerFacets(apiClient, LeaveOutFacets());
      await viewModel.Search.SearchCommand.ExecuteAsync(null);
      await viewModel.Search.PendingFacets;
      Dispatcher.UIThread.RunJobs();
      await test(window, viewModel, clock, apiClient);
    });
  }

  [AvaloniaTheory]
  [InlineData("FilterDocumentTypes", "Contract", "Type: not Contract", SearchFilterKind.DocumentType)]
  [InlineData("FilterDocumentTypes", "No type", "Type: has a type", SearchFilterKind.DocumentType)]
  [InlineData("FilterTags", "Finance", "Tag: not Finance", SearchFilterKind.Tag)]
  [InlineData("FilterUntagged", "No tags", "Tag: has a tag", SearchFilterKind.Tag)]
  [InlineData("FilterFileTypes", "PDF", "File: not PDF", SearchFilterKind.FileType)]
  [InlineData("FilterFileTypes", "Images", "File: not Images", SearchFilterKind.FileType)]
  [InlineData("FilterUploaders", "Jordan Lee", "Uploaded by: not Jordan Lee", SearchFilterKind.UploadedBy)]
  [InlineData("FilterAuthors", "Alex Morgan", "Author: not Alex Morgan", SearchFilterKind.Author)]
  [InlineData("FilterStatusCategories", "Done", "Status: not Done", SearchFilterKind.Status)]
  [InlineData("FilterAssignees", "Unassigned", "Assigned to: anyone", SearchFilterKind.AssignedTo)]
  [InlineData("FilterAssignees", "Accounts payable", "Assigned to: not Accounts payable", SearchFilterKind.AssignedTo)]
  public Task LeaveOut_InTheOverlay_ByButtonAndMinusKey(string list, string label, string words, SearchFilterKind kind) =>
    WithLeaveOutAsync(async (window, viewModel, clock, apiClient) =>
    {
      viewModel.Search.Filters.Panel.IsOpen = true;
      Dispatcher.UIThread.RunJobs();
      Control parent = list == "FilterUntagged" ? Find<TagFilter>(window) : Find<Control>(window, list);
      await LeaveOutAndBackAsync(parent, label, words, kind, viewModel, clock, apiClient);
    });

  private static T Find<T>(Window window)
    where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.IsEffectivelyVisible);

  [AvaloniaTheory]
  [InlineData("QuickTypeFilter", "Contract", "Type: not Contract", SearchFilterKind.DocumentType)]
  [InlineData("QuickStatusFilter", "No status", "Status: has a status", SearchFilterKind.Status)]
  [InlineData("QuickAssignedToFilter", "Jordan Lee", "Assigned to: not Jordan Lee", SearchFilterKind.AssignedTo)]
  [InlineData("QuickTagsFilter", "Finance", "Tag: not Finance", SearchFilterKind.Tag)]
  [InlineData("QuickTagsFilter", "No tags", "Tag: has a tag", SearchFilterKind.Tag)]
  [InlineData("QuickUploadedByFilter", "Me", "Uploaded by: not Me", SearchFilterKind.UploadedBy)]
  public Task LeaveOut_InAQuickList_ByButtonAndMinusKey(string button, string label, string words, SearchFilterKind kind) =>
    WithLeaveOutAsync(async (window, viewModel, clock, apiClient) =>
    {
      Click(window, QuickOpen(window, button));
      await LeaveOutAndBackAsync(QuickList(window, button), label, words, kind, viewModel, clock, apiClient);
      Assert.True(IsOnScreen(QuickList(window, button)));
    });

  [AvaloniaFact]
  public Task LeaveOut_QuickButton_NamesTheOneValue() =>
    WithLeaveOutAsync((window, viewModel, _, _) =>
    {
      Click(window, QuickOpen(window, "QuickTypeFilter"));
      FilterOptionControl option = OptionIn(QuickList(window, "QuickTypeFilter"), "Contract");
      MoveTo(option);
      ClickInItsPopup(LeaveOutOf(option));

      Assert.Equal("Type: not Contract", QuickText(window, "QuickTypeFilter"));
      return Task.CompletedTask;
    });

  [AvaloniaFact]
  public Task LeaveOut_KeyboardFocus_ShowsTheButtonAndAMouseClickDoesNotKeepIt() =>
    WithLeaveOutAsync((window, viewModel, _, _) =>
    {
      viewModel.Search.Filters.Panel.IsOpen = true;
      Dispatcher.UIThread.RunJobs();
      FilterOptionControl option = OptionIn(Find<Control>(window, "FilterDocumentTypes"), "Contract");
      BoxOf(option).Focus(NavigationMethod.Tab);
      Dispatcher.UIThread.RunJobs();
      Assert.True(LeaveOutOf(option).IsVisible);

      FilterOptionControl other = OptionIn(Find<Control>(window, "FilterDocumentTypes"), "Invoice");
      ClickInItsPopup(BoxOf(other));
      window.MouseMove(new Point(2, 2));
      Dispatcher.UIThread.RunJobs();
      Assert.False(LeaveOutOf(option).IsVisible);
      Assert.False(LeaveOutOf(other).IsVisible);
      return Task.CompletedTask;
    });

  [AvaloniaTheory]
  [InlineData(false)]
  [InlineData(true)]
  public Task TagSwitch_AnyClicked_SearchesWithAnyOfTheTags(bool quick) =>
    WithLeaveOutAsync(async (window, viewModel, clock, apiClient) =>
    {
      if (quick)
      {
        Click(window, QuickOpen(window, "QuickTagsFilter"));
      }
      else
      {
        viewModel.Search.Filters.Panel.IsOpen = true;
      }

      Dispatcher.UIThread.RunJobs();
      Control list = quick ? QuickList(window, "QuickTagsFilter") : Find<TagFilter>(window);
      RadioButton Side(string name) => list.GetVisualDescendants().OfType<RadioButton>().Single(b => b.Name == name);
      Assert.True(Side("TagModeAll").IsChecked);
      ClickInItsPopup(BoxOf(OptionIn(list, "Finance")));
      ClickInItsPopup(BoxOf(OptionIn(list, "Legal")));
      await AppliedAsync(viewModel, clock);
      VerifySearched(apiClient, f => f.AllTags && f.TagIds.Count == 2);

      ClickInItsPopup(Side("TagModeAny"));
      await AppliedAsync(viewModel, clock);

      VerifySearched(apiClient, f => !f.AllTags && f.TagIds.Count == 2);
      Assert.False(Side("TagModeAll").IsChecked);
      Assert.Equal(("Documents with every picked tag", "Documents with any of the picked tags"), (ToolTip.GetTip(Side("TagModeAll")), ToolTip.GetTip(Side("TagModeAny"))));

      // "No tags" replaces the tags.
      Assert.Equal(N(8), OptionIn(list, "No tags").GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("facetCount")).Text);
      ClickInItsPopup(BoxOf(OptionIn(list, "No tags")));
      await AppliedAsync(viewModel, clock);
      VerifySearched(apiClient, f => f.IncludeUntagged && f.TagIds.Count == 0);
    });

  [AvaloniaFact]
  public Task LeaveOut_Lists_SaveLightAndDarkScreenshots() =>
    WithLeaveOutAsync((window, viewModel, _, _) =>
    {
      SearchFiltersViewModel filters = viewModel.Search.Filters;
      filters.Panel.IsOpen = true;
      filters.DocumentTypeOptions[0].State = FilterOptionState.LeftOut;
      filters.DocumentTypeOptions[1].State = FilterOptionState.Picked;
      MetadataFilterOption finance = filters.TagOptions[0];
      MetadataFilterOption legal = filters.TagOptions[1];
      finance.State = FilterOptionState.LeftOut;
      legal.State = FilterOptionState.Picked;
      filters.NoTags.State = FilterOptionState.LeftOut;
      filters.Status.Categories[1].IsExpanded = true;
      filters.Status.Categories[1].ToggleExcludedCommand.Execute(null);
      filters.FileTypeGroups[^1].IsExpanded = true;
      filters.FileTypeGroups[^1].Types[0].State = FilterOptionState.LeftOut;
      filters.AssignedTo.Unassigned.State = FilterOptionState.LeftOut;
      MoveTo(OptionIn(Find<Control>(window, "FilterDocumentTypes"), "No type"));
      SaveBothThemes(window, "leave-out-overlay");
      MoveTo(OptionIn(Find<Control>(window, "FilterTags"), "Legal"));
      SaveBothThemes(window, "leave-out-chip-hover");
      filters.Panel.Dismiss();
      Click(window, QuickOpen(window, "QuickTagsFilter"));
      Border list = QuickList(window, "QuickTagsFilter");
      BoxOf(OptionIn(list, "Finance")).Focus(NavigationMethod.Tab);
      SaveBothThemes(window, "leave-out-quick-tags", list);
      SaveBothThemes(window, "leave-out-quick-row");
      return Task.CompletedTask;
    });

  // Runs an action that opens a link's menu and returns the menu's two items.
  private static (MenuItem Only, MenuItem LeaveOut) OpenLinkMenu(Action open)
  {
    List<MenuItem> items = [];
    using (Control.LoadedEvent.AddClassHandler<MenuItem>((item, _) => items.Add(item)))
    {
      open();
      Dispatcher.UIThread.RunJobs();
    }

    return (items.Single(i => i.Name == "FilterLinkOnly"), items.Single(i => i.Name == "FilterLinkLeaveOut"));
  }

  private static void MenuKey(Window window, Control control, bool shiftF10)
  {
    // On Windows Avalonia opens menus with Shift+F10 too; its headless platform knows only the menu key.
    List<KeyGesture> gestures = Application.Current?.PlatformSettings?.HotkeyConfiguration.OpenContextMenu ?? throw new InvalidOperationException("No platform.");
    KeyGesture windows = new(Key.F10, KeyModifiers.Shift);
    if (!gestures.Contains(windows))
    {
      gestures.Add(windows);
    }

    Assert.True(control.Focus(NavigationMethod.Tab));
    PhysicalKey key = shiftF10 ? PhysicalKey.F10 : PhysicalKey.ContextMenu;
    RawInputModifiers modifiers = shiftF10 ? RawInputModifiers.Shift : RawInputModifiers.None;
    window.KeyPressQwerty(key, modifiers);
    window.KeyReleaseQwerty(key, modifiers);
    Dispatcher.UIThread.RunJobs();
  }

  private static Button LinkButton(Control part, SearchFilterKind kind)
  {
    Dispatcher.UIThread.RunJobs();
    return part.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.CommandParameter is FilterLink link && link.Kind == kind);
  }

  [AvaloniaTheory]
  [InlineData(ResultView.List, SearchFilterKind.DocumentType, "Type: not Invoice")]
  [InlineData(ResultView.List, SearchFilterKind.Tag, "Tag: not Finance")]
  [InlineData(ResultView.List, SearchFilterKind.Status, "Status: not In review")]
  [InlineData(ResultView.List, SearchFilterKind.Author, "Author: not Alex Morgan")]
  [InlineData(ResultView.Table, SearchFilterKind.DocumentType, "Type: not Invoice")]
  [InlineData(ResultView.Table, SearchFilterKind.Tag, "Tag: not Finance")]
  [InlineData(ResultView.Table, SearchFilterKind.Status, "Status: not In review")]
  [InlineData(ResultView.Table, SearchFilterKind.AssignedTo, "Assigned to: not Jordan Lee")]
  [InlineData(ResultView.Table, SearchFilterKind.Author, "Author: not Alex Morgan")]
  [InlineData(ResultView.Grid, SearchFilterKind.Status, "Status: not In review")]
  public Task LinkMenu_OnAResult_LeavesTheValueOutWithoutSelectingTheRow(ResultView view, SearchFilterKind kind, string words) =>
    WithWorkResultsAsync(view, async (window, viewModel, apiClient) =>
    {
      string list = view switch { ResultView.Table => "ResultsTable", ResultView.Grid => "ResultsGrid", _ => "ResultsList" };
      foreach (int way in (int[])[0, 1, 2])
      {
        viewModel.Search.Filters.Clear();
        await WaitForAsync(() => !viewModel.Search.IsSearching);
        apiClient.Invocations.Clear();
        Button link = LinkButton(ResultIn(window, list, 1), kind);
        (MenuItem only, MenuItem leaveOut) = OpenLinkMenu(() =>
        {
          if (way == 0)
          {
            RightClick(window, link);
          }
          else
          {
            MenuKey(window, link, shiftF10: way == 2);
          }
        });
        Assert.StartsWith("Show only ", AutomationProperties.GetName(only), StringComparison.Ordinal);
        Assert.StartsWith("Leave out ", AutomationProperties.GetName(leaveOut), StringComparison.Ordinal);
        Assert.Null(viewModel.Search.SelectedResult);

        ClickInItsPopup(leaveOut);
        await WaitForAsync(() => !viewModel.Search.IsSearching);

        Assert.Equal(words, Assert.Single(SearchFilterChips.For(viewModel.Search.Filters)).Text);
        Assert.Null(viewModel.Search.SelectedResult);
        Assert.Empty(viewModel.Documents.Documents);
        Assert.Single(apiClient.Invocations, i => i.Method.Name == nameof(IScriniumApiClient.SearchAsync));
      }
    });

  [AvaloniaFact]
  public Task LinkMenu_ShowOnly_ReplacesThatFilterAndKeepsTheOthersInOneSearch() =>
    WithWorkResultsAsync(ResultView.List, async (window, viewModel, apiClient) =>
    {
      viewModel.Search.Filters.AddTagFilter(LegalTag.Id, "Legal", "purple");
      viewModel.Search.Filters.AddAuthorFilter("Alex Morgan");
      await viewModel.Search.SearchCommand.ExecuteAsync(null);
      apiClient.Invocations.Clear();
      (MenuItem only, _) = OpenLinkMenu(() => RightClick(window, LinkButton(ResultIn(window, "ResultsList", 0), SearchFilterKind.Tag)));
      TopLevel menu = TopLevel.GetTopLevel(only) ?? window;
      Assert.True(new FileInfo(ViewCapture.SavePng(menu, "link-menu")).Length > 0);

      ClickInItsPopup(only);
      await WaitForAsync(() => !viewModel.Search.IsSearching);

      VerifySearched(apiClient, f => f.TagIds.Single() == FinanceTag.Id && f.AuthorNames.Single() == "Alex Morgan");
      Assert.Single(apiClient.Invocations, i => i.Method.Name == nameof(IScriniumApiClient.SearchAsync));
    });

  [AvaloniaTheory]
  [InlineData("PreviewFactsText", SearchFilterKind.DocumentType, "Type: not Invoice")]
  [InlineData("PreviewTags", SearchFilterKind.Tag, "Tag: not Finance")]
  public Task LinkMenu_InThePreview_LeavesTheValueOut(string part, SearchFilterKind kind, string words) =>
    WithWorkResultsAsync(ResultView.List, async (window, viewModel, apiClient) =>
    {
      SearchHit hit = WorkHits()[0];
      apiClient.Setup(c => c.GetBundleSheetsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new BundleSheets(hit.BundleId, 1, []));
      foreach (bool byKey in (bool[])[false, true])
      {
        viewModel.Search.Filters.Clear();
        viewModel.Search.SelectedResult = viewModel.Search.Results[0];
        Dispatcher.UIThread.RunJobs();
        Button link = LinkButton(Find<Control>(window, part), kind);
        (_, MenuItem leaveOut) = OpenLinkMenu(() =>
        {
          if (byKey)
          {
            MenuKey(window, link, shiftF10: true);
          }
          else
          {
            RightClick(window, link);
          }
        });
        ClickInItsPopup(leaveOut);
        await WaitForAsync(() => !viewModel.Search.IsSearching && viewModel.Search.Results.Count > 0);
        Assert.Equal(words, Assert.Single(SearchFilterChips.For(viewModel.Search.Filters)).Text);
      }
    });

  [AvaloniaTheory]
  [InlineData(SearchFilterKind.DocumentType, "Type: not Invoice", false)]
  [InlineData(SearchFilterKind.Tag, "Tag: not Finance", false)]
  [InlineData(SearchFilterKind.Status, "Status: not Received", true)]
  [InlineData(SearchFilterKind.UploadedBy, "Uploaded by: not Dana Smith", true)]
  public Task LinkMenu_InDetailsOfAnOpenDocument_ShowsTheSearchAndKeepsTheDocument(SearchFilterKind kind, string words, bool byKey) =>
    WithWorkDetailsAsync(id => WorkDetails(id) with { CreatedBy = "someone_else", CreatedById = Guid.Parse(DanaPrincipal), CreatedByName = "Dana Smith" }, async (window, viewModel, _, _) =>
    {
      Button link = LinkButton(Find<InspectorDetailsView>(window, "InspectorDetails"), kind);
      link.BringIntoView();
      (_, MenuItem leaveOut) = OpenLinkMenu(() =>
      {
        if (byKey)
        {
          MenuKey(window, link, shiftF10: true);
        }
        else
        {
          RightClick(window, link);
        }
      });

      ClickInItsPopup(leaveOut);
      await viewModel.PendingFilterSearch;
      Dispatcher.UIThread.RunJobs();

      Assert.True(viewModel.IsRailSearchActive);
      Assert.Single(viewModel.Documents.Documents);
      Assert.Equal(words, Assert.Single(SearchFilterChips.For(viewModel.Search.Filters)).Text);
    });
}