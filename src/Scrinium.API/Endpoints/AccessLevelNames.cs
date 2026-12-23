using Scrinium.Core.Security;

namespace Scrinium.API.Endpoints;

/// <summary>The JSON names of access levels, sources and principal kinds.</summary>
public static class AccessLevelNames
{
  /// <summary>Returns the JSON name of <paramref name="level"/>.</summary>
  public static string Of(AccessLevel level) => level switch
  {
    AccessLevel.Read => "read",
    AccessLevel.Write => "write",
    AccessLevel.Delete => "delete",
    AccessLevel.Manage => "manage",
    _ => throw new ArgumentOutOfRangeException(nameof(level), level, "Unknown access level."),
  };

  /// <summary>Reads a level's JSON name (case ignored); <c>null</c> for anything else.</summary>
  public static AccessLevel? Parse(string? name) => name?.Trim().ToLowerInvariant() switch
  {
    "read" => AccessLevel.Read,
    "write" => AccessLevel.Write,
    "delete" => AccessLevel.Delete,
    "manage" => AccessLevel.Manage,
    _ => null,
  };

  /// <summary>Returns the JSON name of <paramref name="source"/>.</summary>
  public static string Of(AclSource source) => source switch
  {
    AclSource.Person => "person",
    AclSource.UploadDefault => "upload_default",
    AclSource.TagGrant => "tag_grant",
    AclSource.TagHandOff => "tag_hand_off",
    _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown ACL source."),
  };

  /// <summary>Returns the JSON name of <paramref name="kind"/>.</summary>
  public static string Of(PrincipalKind kind) => kind switch
  {
    PrincipalKind.User => "user",
    PrincipalKind.Group => "group",
    PrincipalKind.Role => "role",
    PrincipalKind.Service => "service",
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown principal kind."),
  };

  /// <summary>Reads a picker kind's JSON name (case ignored): only <c>user</c> and <c>group</c>; <c>null</c> for anything else.</summary>
  public static PrincipalKind? ParsePickerKind(string? name) => name?.Trim().ToLowerInvariant() switch
  {
    "user" => PrincipalKind.User,
    "group" => PrincipalKind.Group,
    _ => null,
  };
}