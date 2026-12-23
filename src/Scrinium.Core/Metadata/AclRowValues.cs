using Scrinium.Core.Security;

namespace Scrinium.Core.Metadata;

/// <summary>An ACL row as a <c>BundleAccessChanged</c> event records it (POC-5b).</summary>
/// <param name="Token">The principal token.</param>
/// <param name="Level"><c>read</c>, <c>write</c>, <c>delete</c> or <c>manage</c>.</param>
/// <param name="Source"><c>person</c>, <c>upload_default</c>, <c>tag_grant</c> or <c>tag_hand_off</c>.</param>
/// <param name="RuleId">The Access tag grant of a tag row; <c>null</c> for direct rows.</param>
public sealed record AclRowValues(string Token, string Level, string Source, Guid? RuleId)
{
  /// <summary>Records <paramref name="entry"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="entry"/> is null.</exception>
  public static AclRowValues From(AccessEntry entry)
  {
    ArgumentNullException.ThrowIfNull(entry);
    string level = entry.Level switch
    {
      AccessLevel.Read => "read",
      AccessLevel.Write => "write",
      AccessLevel.Delete => "delete",
      _ => "manage",
    };
    string source = entry.Source switch
    {
      AclSource.Person => "person",
      AclSource.UploadDefault => "upload_default",
      AclSource.TagGrant => "tag_grant",
      _ => "tag_hand_off",
    };
    return new AclRowValues(entry.Token, level, source, entry.RuleId?.Value);
  }
}