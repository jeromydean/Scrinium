namespace Scrinium.API.Authentication;

/// <summary>Who gets access to new documents by default, bound from the <see cref="SectionName"/> section (SEC-1).</summary>
public sealed class AccessOptions
{
  /// <summary>The configuration section these options are bound from.</summary>
  public const string SectionName = "Access";

  /// <summary>
  /// The group that gets Read on every new upload, and the fallback for services without their own
  /// default; <c>null</c> (or a blank group id) keeps a person's upload private to them.
  /// </summary>
  public GroupReference? DefaultGroup { get; set; }
}