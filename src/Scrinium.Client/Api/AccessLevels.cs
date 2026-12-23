namespace Scrinium.Client.Api;

/// <summary>The ACL levels as the API names them, lowest first.</summary>
public static class AccessLevels
{
  /// <summary>Find, view and download.</summary>
  public const string Read = "read";

  /// <summary>Also upload into the document and move its pages.</summary>
  public const string Write = "write";

  /// <summary>Also delete.</summary>
  public const string Delete = "delete";

  /// <summary>Also change who has access.</summary>
  public const string Manage = "manage";

  /// <summary>Every level, lowest first.</summary>
  public static IReadOnlyList<string> All { get; } = [Read, Write, Delete, Manage];
}