namespace Scrinium.Client.Inspecting;

/// <summary>One key of a file's metadata in the file metadata window (UI-42).</summary>
/// <param name="FileName">The file it belongs to.</param>
/// <param name="Name">The readable name, e.g. "Creator tool"; the key itself when it has none.</param>
/// <param name="Value">The full value, repeated keys joined, as the inspector shows it.</param>
/// <param name="Key">The key as stored, e.g. <c>creator_app</c>.</param>
public sealed record FileMetadataRow(string FileName, string Name, string Value, string Key)
{
  /// <summary>The value on one line, for the grid.</summary>
  public string ValueLine { get; } = InspectorFormat.OneLine(Value);
}