using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Scrinium.Desktop.Views.Search;

namespace Scrinium.Desktop.Tests;

public sealed class FilterColumnsPanelTests
{
  [Theory]
  [InlineData(0, 4, 1)]
  [InlineData(443, 4, 1)]
  [InlineData(444, 4, 2)]
  [InlineData(678, 4, 3)]
  [InlineData(912, 4, 4)]
  [InlineData(3000, 4, 4)]
  [InlineData(3000, 0, 1)]
  public void ColumnCount_Width_IsAsManyAsFitUpToOnePerGroup(double width, int groups, int expected)
  {
    Assert.Equal(expected, FilterColumnsPanel.ColumnCount(width, groups));
  }

  [Theory]
  [InlineData(1, new[] { 0, 0, 0, 0 })]
  [InlineData(2, new[] { 0, 0, 1, 1 })]
  [InlineData(3, new[] { 0, 0, 1, 2 })]
  [InlineData(4, new[] { 0, 1, 2, 3 })]
  public void ColumnOf_FourGroups_KeepsTheirOrder(int columns, int[] expected)
  {
    Assert.Equal(expected, Enumerable.Range(0, 4).Select(g => FilterColumnsPanel.ColumnOf(g, 4, columns)));
  }

  [Theory]
  [InlineData(500, 1, 500)]
  [InlineData(444, 2, 210)]
  [InlineData(3000, 4, 320)]
  [InlineData(0, 1, 0)]
  public void ColumnWidth_Width_IsAnEqualShareUpToTheMaximum(double width, int columns, double expected)
  {
    Assert.Equal(expected, FilterColumnsPanel.ColumnWidth(width, columns));
  }

  [AvaloniaFact]
  public void Arrange_ThreeColumns_StacksTheFirstTwoGroupsAndIsAsHighAsTheTallestColumn()
  {
    FilterColumnsPanel panel = new();
    foreach (double height in new[] { 100.0, 50.0, 80.0, 120.0 })
    {
      panel.Children.Add(new Border { Height = height });
    }

    panel.Measure(new Size(678, double.PositiveInfinity));
    panel.Arrange(new Rect(panel.DesiredSize));

    Assert.Equal(new Size(678, 168), panel.DesiredSize);
    Assert.Equal(
      [new Rect(0, 0, 210, 100), new Rect(0, 118, 210, 50), new Rect(234, 0, 210, 80), new Rect(468, 0, 210, 120)],
      panel.Children.Select(c => c.Bounds));
  }

  [AvaloniaFact]
  public void Measure_NoGroups_IsEmpty()
  {
    FilterColumnsPanel panel = new();

    panel.Measure(new Size(678, double.PositiveInfinity));

    Assert.Equal(0, panel.DesiredSize.Height);
  }
}