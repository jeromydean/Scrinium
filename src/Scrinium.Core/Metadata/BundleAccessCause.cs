namespace Scrinium.Core.Metadata;

/// <summary>Why an Access tag changed a bundle's ACL rows, as <see cref="BundleAccessChange.Cause"/> names it (POC-5b).</summary>
public static class BundleAccessCause
{
  /// <summary>The tag was added.</summary>
  public const string TagAdded = "tag_added";

  /// <summary>The tag was removed.</summary>
  public const string TagRemoved = "tag_removed";

  /// <summary>The tag's grants changed and the re-apply brought the bundle in line.</summary>
  public const string RuleChanged = "rule_changed";
}