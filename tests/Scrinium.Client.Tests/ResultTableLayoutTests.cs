using Scrinium.Client.Preferences;
using Scrinium.Client.ViewModels;

namespace Scrinium.Client.Tests;

// UI-47: which columns of the results table show, and how wide.
public sealed class ResultTableLayoutTests
{
  // Every column but Title at its default width: 1,214 px.
  private const int AllDefaults = 64 + 80 + 160 + 140 + 130 + 130 + 96 + 96 + 64 + 150 + 104;

  private static readonly ResultTableColumn[] WorkColumns = [ResultTableColumn.Status, ResultTableColumn.AssignedTo, ResultTableColumn.Due, ResultTableColumn.DocumentDate];

  private static ResultTableLayout Layout(double available, ResultTableColumnWidths? chosen = null, params ResultTableColumn[] unused) =>
    ResultTableLayout.For(available, unused, chosen ?? ResultTableColumnWidths.Default);

  private static List<ResultTableColumn> Hidden(ResultTableLayout layout) =>
    Enum.GetValues<ResultTableColumn>().Where(c => !layout.Shows(c)).ToList();

  [Fact]
  public void For_Wide_GivesTheDefaultsAndTitleTheRest()
  {
    ResultTableLayout layout = Layout(AllDefaults + 500);

    Assert.Empty(Hidden(layout));
    Assert.All(Enum.GetValues<ResultTableColumn>().Where(c => c != ResultTableColumn.Title), c => Assert.Equal(ResultTableColumnLimits.Of(c).Default, layout.WidthOf(c)));
    Assert.Equal(500, layout.WidthOf(ResultTableColumn.Title));
  }

  [Fact]
  public void For_NotLaidOutYet_ShowsEveryUsedColumn()
  {
    ResultTableLayout layout = Layout(0, null, WorkColumns);

    Assert.Equal(WorkColumns, Hidden(layout));
    Assert.Equal(ResultTableLayout.MinTitleWidth, layout.WidthOf(ResultTableColumn.Title));
  }

  // Each width is one pixel too narrow for the columns still shown.
  [Theory]
  [InlineData(AllDefaults + 200, 0)]
  [InlineData(AllDefaults + 199, 1)]
  [InlineData(AllDefaults + 199 - 150, 2)]
  [InlineData(AllDefaults + 199 - 150 - 96, 3)]
  [InlineData(AllDefaults + 199 - 150 - 96 - 130, 4)]
  [InlineData(AllDefaults + 199 - 150 - 96 - 130 - 96, 5)]
  [InlineData(AllDefaults + 199 - 150 - 96 - 130 - 96 - 160, 6)]
  [InlineData(AllDefaults + 199 - 150 - 96 - 130 - 96 - 160 - 140, 7)]
  [InlineData(AllDefaults + 199 - 150 - 96 - 130 - 96 - 160 - 140 - 130, 8)]
  public void For_Narrower_HidesOneMoreColumnInOrder(double available, int hidden)
  {
    ResultTableLayout layout = Layout(available);

    Assert.Equal(ResultTableLayout.HideOrder.Take(hidden).Order(), Hidden(layout));
    Assert.True(layout.WidthOf(ResultTableColumn.Title) >= ResultTableLayout.MinTitleWidth);
  }

  [Fact]
  public void For_ChosenWideColumn_HidesOthersSooner()
  {
    ResultTableLayout layout = Layout(AllDefaults + 200, new ResultTableColumnWidths(Tags: 300));

    Assert.Equal([ResultTableColumn.Author], Hidden(layout));
    Assert.Equal(300, layout.WidthOf(ResultTableColumn.Tags));
    Assert.Equal(210, layout.WidthOf(ResultTableColumn.Title));
  }

  [Fact]
  public void For_UnusedColumns_TakeNoSpace()
  {
    ResultTableLayout layout = Layout(1000, null, WorkColumns);

    Assert.Equal(WorkColumns, Hidden(layout));
    Assert.Equal(1000 - 64 - 80 - 160 - 140 - 64 - 150 - 104, layout.WidthOf(ResultTableColumn.Title));
  }

  [Fact]
  public void For_NothingLeftToHide_GivesTheRestTheirDefaultsAgain()
  {
    ResultTableLayout layout = Layout(418, new ResultTableColumnWidths(FileType: 160, Number: 240, Pages: 56));

    Assert.Equal(64, layout.WidthOf(ResultTableColumn.FileType));
    Assert.Equal(80, layout.WidthOf(ResultTableColumn.Number));
    Assert.Equal(56, layout.WidthOf(ResultTableColumn.Pages));
    Assert.Equal(218, layout.WidthOf(ResultTableColumn.Title));
  }

  [Fact]
  public void For_NarrowerThanTheFixedColumns_TitleIsNeverNegative()
  {
    Assert.Equal(0, Layout(100).WidthOf(ResultTableColumn.Title));
  }

  [Theory]
  [InlineData(AllDefaults + 250, 210)]
  [InlineData(AllDefaults + 200, 160)]
  [InlineData(AllDefaults + 2000, 600)]
  public void MaxWidthOf_Tags_StopsWhereTitleIsAtItsMinimumOrAtTheLimit(double available, double expected)
  {
    Assert.Equal(expected, Layout(available).MaxWidthOf(ResultTableColumn.Tags));
  }

  [Fact]
  public void For_NullArguments_ThrowsArgumentNullException()
  {
    Assert.Throws<ArgumentNullException>(() => ResultTableLayout.For(1000, null!, ResultTableColumnWidths.Default)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => ResultTableLayout.For(1000, [], null!)); // null! tests the guard.
    Assert.Throws<ArgumentNullException>(() => Layout(1000).IsSameAs(null!)); // null! tests the guard.
  }

  [Fact]
  public void Title_HasNoWidthOfItsOwn()
  {
    Assert.Null(ResultTableColumnWidths.Default.Of(ResultTableColumn.Title));
    Assert.Throws<ArgumentOutOfRangeException>(() => ResultTableColumnWidths.Default.With(ResultTableColumn.Title, 300));
    Assert.Throws<ArgumentOutOfRangeException>(() => ResultTableColumnLimits.Of(ResultTableColumn.Title));
  }

  [Fact]
  public void WithThenOf_EveryColumn_ReturnsItsOwnWidth()
  {
    ResultTableColumn[] columns = Enum.GetValues<ResultTableColumn>().Where(c => c != ResultTableColumn.Title).ToArray();
    ResultTableColumnWidths widths = columns.Aggregate(ResultTableColumnWidths.Default, (w, c) => w.With(c, 100 + (int)c));

    Assert.All(columns, c => Assert.Equal(100 + (int)c, widths.Of(c)));
  }
}