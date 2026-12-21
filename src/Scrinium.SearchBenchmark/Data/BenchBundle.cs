namespace Scrinium.SearchBenchmark.Data;

/// <summary>A synthetic bundle. Its sheets are not kept: <see cref="BenchDocuments"/> rebuilds them.</summary>
/// <param name="Index">The bundle's number, from 0.</param>
/// <param name="Id">The bundle's id.</param>
/// <param name="ContainerIndex">The container the bundle is in.</param>
/// <param name="SheetCount">How many sheets the bundle has.</param>
/// <param name="FirstSheet">The global number of the bundle's first sheet, from 0.</param>
/// <param name="OverrideTokens">The bundle's own tokens, which replace its container's, or <c>null</c>.</param>
public sealed record BenchBundle(int Index, Guid Id, int ContainerIndex, int SheetCount, long FirstSheet, IReadOnlyList<string>? OverrideTokens)
{
  /// <summary>Whether the bundle has its own tokens.</summary>
  public bool IsOverridden => OverrideTokens is not null;

  /// <summary>The bundle's document number.</summary>
  public long DocumentNumber => Index + 1L;
}