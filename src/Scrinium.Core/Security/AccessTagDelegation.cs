namespace Scrinium.Core.Security;

/// <summary>An Access tag's delegation as an Access administrator sets it (POC-5b): the groups that may add it and those that may remove it.</summary>
/// <param name="Add">Group tokens that may add the tag; empty means only people with Manage.</param>
/// <param name="Remove">Group tokens that may remove the tag; empty means only people with Manage.</param>
public sealed record AccessTagDelegation(IReadOnlyList<string> Add, IReadOnlyList<string> Remove)
{
  /// <summary>No delegation: only people with Manage may add or remove the tag.</summary>
  public static AccessTagDelegation None { get; } = new([], []);
}
