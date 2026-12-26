namespace Scrinium.Desktop.Views.Home;

/// <summary>One segment of Home's chart (UI-23a).</summary>
/// <param name="Series">The stack's index, bottom first.</param>
/// <param name="Column">The column's index, oldest first.</param>
public readonly record struct ChartSegment(int Series, int Column);