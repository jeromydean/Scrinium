using Scrinium.Client.Api;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// WORK-1: the filters by status, assignee and day.
public sealed class WorkFiltersViewModelTests
{
  private static readonly StatusSummary Received = new(Guid.NewGuid(), "Received", null, StatusCategories.New, false);
  private static readonly StatusSummary Review = new(Guid.NewGuid(), "In review", null, StatusCategories.InProgress, false);
  private static readonly StatusSummary Waiting = new(Guid.NewGuid(), "Waiting", null, StatusCategories.InProgress, false);
  private static readonly StatusSummary OldStatus = new(Guid.NewGuid(), "Parked", null, StatusCategories.InProgress, true);
  private static readonly StatusSummary Approved = new(Guid.NewGuid(), "Approved", null, StatusCategories.Done, false);

  private static SearchFacets Facets(
    IReadOnlyList<FacetStatus>? statuses = null,
    IReadOnlyList<FacetStatusCategory>? categories = null,
    IReadOnlyList<FacetAssignee>? assignees = null) =>
    new([], [], [], [], null, new FacetHistogram("day", "UTC", []), 1, Statuses: statuses, StatusCategories: categories, AssignedTo: assignees);

  private static StatusFilterViewModel StatusFilter()
  {
    StatusFilterViewModel filter = new();
    filter.SetStatuses([Received, Review, Waiting, OldStatus, Approved]);
    return filter;
  }

  private static StatusCategoryOption Category(StatusFilterViewModel filter, string category) => filter.Categories.Single(c => c.Category == category);

  [Fact]
  public void Toggle_Category_SendsTheCategoryAndTicksItsStatuses()
  {
    StatusFilterViewModel filter = StatusFilter();
    int changes = 0;
    filter.Changed += (_, _) => changes++;

    Category(filter, StatusCategories.InProgress).ToggleCommand.Execute(null);

    Assert.Equal([StatusCategories.InProgress], filter.SelectedCategories);
    Assert.Empty(filter.SelectedStatusIds);
    Assert.Equal(["In progress"], filter.SelectedNames);
    Assert.All(Category(filter, StatusCategories.InProgress).Statuses, s => Assert.True(s.IsSelected));
    Assert.Equal(1, changes);
  }

  [Fact]
  public void IsSelected_OneStatus_SendsItsIdAndLeavesTheCategoryHalfTicked()
  {
    StatusFilterViewModel filter = StatusFilter();
    StatusCategoryOption inProgress = Category(filter, StatusCategories.InProgress);

    inProgress.Statuses.Single(s => s.Id == Review.Id).IsSelected = true;

    Assert.Null(inProgress.IsChecked);
    Assert.Empty(filter.SelectedCategories);
    Assert.Equal([Review.Id], filter.SelectedStatusIds);
    Assert.Equal(["In review"], filter.SelectedNames);
  }

  [Fact]
  public void ToggleThenUntickOne_WholeCategory_SendsTheOtherStatuses()
  {
    StatusFilterViewModel filter = StatusFilter();
    StatusCategoryOption inProgress = Category(filter, StatusCategories.InProgress);
    inProgress.ToggleCommand.Execute(null);

    inProgress.Statuses.Single(s => s.Id == Review.Id).IsSelected = false;

    Assert.Null(inProgress.IsChecked);
    Assert.Empty(filter.SelectedCategories);
    Assert.DoesNotContain(Review.Id, filter.SelectedStatusIds);
    Assert.Contains(Waiting.Id, filter.SelectedStatusIds);
  }

  [Fact]
  public void SetStatuses_CategoryTickedAndAStatusAdded_StillSendsTheCategory()
  {
    StatusFilterViewModel filter = StatusFilter();
    Category(filter, StatusCategories.Done).ToggleCommand.Execute(null);

    filter.SetStatuses([Received, Review, Waiting, Approved, new StatusSummary(Guid.NewGuid(), "Filed", null, StatusCategories.Done, false)]);

    Assert.Equal([StatusCategories.Done], filter.SelectedCategories);
    Assert.True(Category(filter, StatusCategories.Done).IsChecked);
  }

  [Fact]
  public void ApplyCounts_Answer_CountsCategoriesStatusesAndNoStatus()
  {
    StatusFilterViewModel filter = StatusFilter();

    filter.ApplyCounts(Facets([new FacetStatus(Review.Id, 4), new FacetStatus(null, 9)], [new FacetStatusCategory(StatusCategories.InProgress, 5)]));

    Assert.Equal((5, 0), (Category(filter, StatusCategories.InProgress).Count, Category(filter, StatusCategories.New).Count));
    Assert.Equal([4L, 0L], Category(filter, StatusCategories.InProgress).VisibleStatuses.Select(s => s.Count));
    Assert.Equal(9, filter.NoStatus.Count);

    filter.ApplyCounts(null);
    Assert.Null(filter.NoStatus.Count);
  }

  [Fact]
  public void ShowArchived_OnAndOff_ListsArchivedStatusesOnlyThen()
  {
    StatusFilterViewModel filter = StatusFilter();
    Assert.Equal(["In review", "Waiting"], Category(filter, StatusCategories.InProgress).VisibleStatuses.Select(s => s.Name));

    filter.ShowArchived(true);

    Assert.Contains("Parked (archived)", Category(filter, StatusCategories.InProgress).VisibleStatuses.Select(s => s.Label));
  }

  [Fact]
  public void Add_UnknownStatus_IsListedAndSelected()
  {
    StatusFilterViewModel filter = new();
    Guid id = Guid.NewGuid();

    filter.Add(id, "Approved", StatusCategories.Done);

    Assert.Equal([id], filter.SelectedStatusIds);
    Assert.Empty(filter.SelectedCategories);
    Assert.Equal(["Approved"], Category(filter, StatusCategories.Done).VisibleStatuses.Select(s => s.Name));
  }

  [Fact]
  public void Clear_SeveralSet_EmptiesWithOneChange()
  {
    StatusFilterViewModel filter = StatusFilter();
    filter.NoStatus.IsSelected = true;
    Category(filter, StatusCategories.New).ToggleCommand.Execute(null);
    int changes = 0;
    filter.Changed += (_, _) => changes++;

    filter.Clear();
    filter.Clear();

    Assert.False(filter.IsSet);
    Assert.Equal(1, changes);
  }

  [Fact]
  public void Find_LongList_OpensTheCategoriesThatMatchAndClosesThemAgain()
  {
    StatusFilterViewModel filter = new();
    filter.SetStatuses([.. Enumerable.Range(1, 11).Select(i => new StatusSummary(Guid.NewGuid(), "Step " + i, null, StatusCategories.InProgress, false)), Approved]);
    Assert.True(filter.Find.IsVisible);

    filter.Find.Text = "appr";

    StatusCategoryOption done = Assert.Single(filter.Categories);
    Assert.True(done.IsExpanded);
    Assert.False(filter.IsNoStatusVisible);

    filter.Find.Text = null;
    Assert.Equal(4, filter.Categories.Count);
    Assert.False(Category(filter, StatusCategories.Done).IsExpanded);
  }

  [Fact]
  public void AssigneeOptions_Counts_OrderIsMeUnassignedMyGroupsThenOthersByCount()
  {
    AssigneeFilterViewModel filter = new();
    Guid me = Guid.NewGuid();
    filter.SetCaller(me, "Alex Morgan");

    filter.ApplyCounts(Facets(assignees:
    [
      new FacetAssignee("p-2", BundleAccessEntry.UserKind, "Dana Smith", false, false, 3),
      new FacetAssignee("p-3", BundleAccessEntry.UserKind, "Sam Lee", false, false, 8),
      new FacetAssignee("g-1", BundleAccessEntry.GroupKind, "Finance team", false, true, 2),
      new FacetAssignee(me.ToString(), BundleAccessEntry.UserKind, "Alex Morgan", true, false, 1),
      new FacetAssignee(null, null, null, false, false, 20),
    ]));

    Assert.Equal(["Me", "Unassigned", "Finance team", "Sam Lee", "Dana Smith"], filter.Options.Select(o => o.Label));
    Assert.Equal([1L, 20L, 2L, 8L, 3L], filter.Options.Select(o => o.Count));
  }

  [Fact]
  public void AssigneeAdd_SomebodyWithoutACount_IsListedSelectedAndCleared()
  {
    AssigneeFilterViewModel filter = new();
    int changes = 0;
    filter.Changed += (_, _) => changes++;

    filter.Add("p-9", "Robin Park", isMe: false);
    filter.Unassigned.IsSelected = true;
    Assert.Equal(["Robin Park", "Unassigned"], filter.Selected.Select(o => o.Label).Order(StringComparer.Ordinal));

    filter.Clear();
    Assert.False(filter.IsSet);
    Assert.Equal(3, changes);
  }

  [Fact]
  public void DayChoice_Second_ReplacesTheFirstWithOneChange()
  {
    DayFilterViewModel due = DayFilterViewModel.ForDue();
    due.Choices[0].IsSelected = true;
    int changes = 0;
    due.Changed += (_, _) => changes++;

    due.Choices[2].IsSelected = true;

    Assert.Equal(new DaySelection(DayChoiceNames.Next7), due.Selection);
    Assert.Equal("Next 7 days", due.Description);
    Assert.Equal(1, changes);
  }

  [Fact]
  public void DayRange_FromSet_ReplacesTheChoiceAndAChoiceReplacesTheRange()
  {
    DayFilterViewModel due = DayFilterViewModel.ForDue();
    due.Choices[0].IsSelected = true;

    due.From = new DateTime(2026, 12, 1);
    Assert.Equal(new DaySelection(null, new DateOnly(2026, 12, 1)), due.Selection);
    due.To = new DateTime(2026, 11, 1);
    Assert.True(due.IsRangeInvalid);

    due.Choices[4].IsSelected = true;
    Assert.Equal(new DaySelection(DayChoiceNames.None), due.Selection);
    Assert.Equal("none", due.Description);
  }

  [Fact]
  public void DayFilters_Choices_AreTheOnesTheServerKnows()
  {
    Assert.Equal(["overdue", "today", "next7", "next30", "none"], DayFilterViewModel.ForDue().Choices.Select(c => c.Choice));
    Assert.Equal(["expired", "next30", "next90", "none"], DayFilterViewModel.ForExpires().Choices.Select(c => c.Choice));
    Assert.Equal(["this_month", "last_month", "this_year", "last_year", "none"], DayFilterViewModel.ForDocumentDate().Choices.Select(c => c.Choice));
  }

  [Fact]
  public void DayApplyCounts_ChoiceMissing_IsZero()
  {
    DayFilterViewModel expires = DayFilterViewModel.ForExpires();

    expires.ApplyCounts([new FacetDayChoice(DayChoiceNames.Expired, 6)]);

    Assert.Equal([6L, 0L, 0L, 0L], expires.Choices.Select(c => c.Count));
  }
}