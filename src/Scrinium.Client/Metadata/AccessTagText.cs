using System.Globalization;
using Scrinium.Client.Api;

namespace Scrinium.Client.Metadata;

/// <summary>
/// The words the client shows for Access tags (POC-5b): a grant as "Coding gets Write while this tag is on", the
/// shield's tooltip and its accessible name.
/// </summary>
public static class AccessTagText
{
  /// <summary>The shield icon's accessible name.</summary>
  public const string ShieldName = "Access tag";

  /// <summary>Returns a level as shown, e.g. "Write" for <c>write</c>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="level"/> is null.</exception>
  public static string LevelName(string level)
  {
    ArgumentNullException.ThrowIfNull(level);
    return level.Length == 0 ? level : string.Concat(char.ToUpperInvariant(level[0]).ToString(), level[1..].ToLowerInvariant());
  }

  /// <summary>Returns what a grant gives, e.g. "Coding gets Write while this tag is on".</summary>
  /// <exception cref="ArgumentNullException"><paramref name="grant"/> is null.</exception>
  public static string GrantLine(AccessTagGrant grant)
  {
    ArgumentNullException.ThrowIfNull(grant);
    return string.Format(CultureInfo.InvariantCulture, "{0} gets {1} while this tag is on", grant.GroupName, LevelName(grant.Level));
  }

  /// <summary>
  /// Returns the shield's tooltip: "Access tag: Coding gets Write while this tag is on", the grants joined with
  /// "; ", or just "Access tag" when the grants aren't known.
  /// </summary>
  public static string Tip(IReadOnlyList<AccessTagGrant>? grants) =>
    grants is null || grants.Count == 0 ? ShieldName : string.Concat(ShieldName, ": ", string.Join("; ", grants.Select(GrantLine)));
}