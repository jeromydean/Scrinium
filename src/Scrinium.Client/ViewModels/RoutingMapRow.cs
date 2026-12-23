namespace Scrinium.Client.ViewModels;

/// <summary>One row of the routing map (POC-5b): a group and a cell per active Access tag, in the columns' order.</summary>
/// <param name="GroupName">The group.</param>
/// <param name="Cells">One cell per column.</param>
public sealed record RoutingMapRow(string GroupName, IReadOnlyList<RoutingMapCellItem> Cells);
