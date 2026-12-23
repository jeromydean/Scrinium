namespace Scrinium.Core.Health;

/// <summary>The database's size and its largest tables (ADMIN-1).</summary>
/// <param name="TotalBytes">The database's size on disk.</param>
/// <param name="LargestTables">The largest tables, largest first.</param>
public sealed record DatabaseSize(long TotalBytes, IReadOnlyList<TableSize> LargestTables)
{
  /// <summary>How many tables are listed.</summary>
  public const int TablesListed = 5;
}