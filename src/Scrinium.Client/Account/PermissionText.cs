namespace Scrinium.Client.Account;

/// <summary>What each permission lets a person do, in plain words, for "My account" (UI-33).</summary>
public static class PermissionText
{
  /// <summary>What every signed-in person can do; it needs no permission.</summary>
  public const string Everyone = "Search and open documents shared with you";

  private static readonly Dictionary<string, string> Sentences = new(StringComparer.Ordinal)
  {
    ["documents.upload"] = "Upload documents",
    ["uploads.view-all"] = "See everyone's uploads",
    ["uploads.retry-all"] = "Retry anyone's failed uploads",
    ["access.manage-any"] = "Change who can open any document",
    ["roles.manage"] = "Choose which groups get which roles",
    ["system.health"] = "See system status and the search index",
    ["system.maintain"] = "Rebuild the search index, retry failed background work and clean up the services list",
    ["metadata.manage"] = "Manage tags and document types",
    ["access-tags.manage"] = "Manage Access tags and who they give access to",
  };

  /// <summary>
  /// Returns the sentence for <paramref name="permission"/>, or the permission itself when it is unknown, so an API
  /// newer than the app never hides one.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="permission"/> is null.</exception>
  public static string For(string permission)
  {
    ArgumentNullException.ThrowIfNull(permission);
    return Sentences.GetValueOrDefault(permission, permission);
  }
}