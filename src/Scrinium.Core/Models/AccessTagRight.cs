namespace Scrinium.Core.Models;

/// <summary>What an Access tag's delegation lets a group do without Manage on the document (POC-5b).</summary>
public enum AccessTagRight
{
  /// <summary>Add the tag.</summary>
  Add = 1,

  /// <summary>Remove the tag.</summary>
  Remove = 2,
}
