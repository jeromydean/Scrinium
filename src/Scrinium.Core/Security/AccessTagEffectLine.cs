namespace Scrinium.Core.Security;

/// <summary>One line of what adding or removing an Access tag changes (POC-5b), e.g. "Coding gets Write while this tag is on".</summary>
/// <param name="Kind">What happens.</param>
/// <param name="GroupName">The group's display name; <c>null</c> for lines about the caller.</param>
/// <param name="Level">The level gained, held, lost or kept; <c>null</c> for <see cref="AccessTagEffectKind.CallerLosesSight"/>.</param>
public sealed record AccessTagEffectLine(AccessTagEffectKind Kind, string? GroupName, AccessLevel? Level)
{
  /// <summary>Whether the line is about the caller (shown first and emphasised).</summary>
  public bool AboutCaller => Kind is AccessTagEffectKind.CallerLosesSight or AccessTagEffectKind.CallerLoses;

  /// <summary>The line for one document.</summary>
  public string Text => Kind switch
  {
    AccessTagEffectKind.CallerLosesSight => "You will no longer see this document",
    AccessTagEffectKind.CallerLoses => $"You will lose {LevelName} on this document",
    AccessTagEffectKind.Gets => $"{GroupName} gets {LevelName} while this tag is on",
    AccessTagEffectKind.AlreadyHas => $"{GroupName} already has {LevelName}",
    AccessTagEffectKind.Loses => $"{GroupName} loses {LevelName}",
    AccessTagEffectKind.Keeps => $"{GroupName} keeps {LevelName}",
    _ => throw new InvalidOperationException("Unknown effect kind."),
  };

  /// <summary>The line summed over <paramref name="documents"/> documents, e.g. "Coding gets Write on 38 documents".</summary>
  public string TextFor(int documents)
  {
    string count = documents == 1 ? "1 document" : $"{documents} documents";
    return Kind switch
    {
      AccessTagEffectKind.CallerLosesSight => $"You will no longer see {count}",
      AccessTagEffectKind.CallerLoses => $"You will lose {LevelName} on {count}",
      AccessTagEffectKind.Gets => $"{GroupName} gets {LevelName} on {count}",
      AccessTagEffectKind.AlreadyHas => $"{GroupName} already has {LevelName} on {count}",
      AccessTagEffectKind.Loses => $"{GroupName} loses {LevelName} on {count}",
      AccessTagEffectKind.Keeps => $"{GroupName} keeps {LevelName} on {count}",
      _ => throw new InvalidOperationException("Unknown effect kind."),
    };
  }

  private string LevelName => Level?.ToString() ?? string.Empty;
}