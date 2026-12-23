namespace Scrinium.Core.Security;

/// <summary>The kind of an <see cref="AccessTagEffectLine"/>.</summary>
public enum AccessTagEffectKind
{
  /// <summary>The caller will no longer see the document.</summary>
  CallerLosesSight = 1,

  /// <summary>The caller's level drops.</summary>
  CallerLoses = 2,

  /// <summary>A group gets a grant's level while the tag is on.</summary>
  Gets = 3,

  /// <summary>A group already holds at least the grant's level, so the grant changes nothing for it.</summary>
  AlreadyHas = 4,

  /// <summary>A group loses a level when the tag goes.</summary>
  Loses = 5,

  /// <summary>A group keeps a level after the tag goes (hand-off Read, or another row).</summary>
  Keeps = 6,
}