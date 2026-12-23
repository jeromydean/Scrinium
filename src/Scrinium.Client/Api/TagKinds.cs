namespace Scrinium.Client.Api;

/// <summary>The kinds of tag the API names (POC-5b): Tags describe, Access tags grant access while they are on.</summary>
public static class TagKinds
{
  /// <summary>A Tag.</summary>
  public const string Tag = "tag";

  /// <summary>An Access tag.</summary>
  public const string Access = "access";

  /// <summary>Returns whether <paramref name="kind"/> names an Access tag.</summary>
  public static bool IsAccess(string? kind) => string.Equals(kind, Access, StringComparison.OrdinalIgnoreCase);
}