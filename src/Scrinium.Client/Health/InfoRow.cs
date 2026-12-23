namespace Scrinium.Client.Health;

/// <summary>One line of a table on the admin pages (ADMIN-1): a label, a value and an optional detail.</summary>
/// <param name="Label">What the line is about, e.g. a stage or a node.</param>
/// <param name="Value">Its main number or state.</param>
/// <param name="Detail">More about it, or <c>null</c>.</param>
/// <param name="IsWarning"><c>true</c> to mark the line.</param>
/// <param name="Source">What the line shows, for its button (e.g. a dead-letter group), or <c>null</c>.</param>
public sealed record InfoRow(string Label, string Value, string? Detail = null, bool IsWarning = false, object? Source = null)
{
  /// <summary><c>true</c> when <see cref="Detail"/> is set.</summary>
  public bool HasDetail => !string.IsNullOrEmpty(Detail);
}