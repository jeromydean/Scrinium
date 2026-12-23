using Scrinium.Core.Security;

namespace Scrinium.API.Endpoints;

/// <summary>
/// The body of <c>GET /api/bundles/{id}/tags/{tagId}/effect</c> and <c>POST /api/bundles/tags/effect</c> (POC-5b):
/// what the change would do to access, the lines about the caller first. Empty for Tags, which grant nothing.
/// </summary>
/// <param name="Lines">The lines.</param>
public sealed record AccessTagEffectResponse(IReadOnlyList<AccessTagEffectLineResponse> Lines)
{
  /// <summary>The lines for one document.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="lines"/> is null.</exception>
  public static AccessTagEffectResponse ForOne(IReadOnlyList<AccessTagEffectLine> lines)
  {
    ArgumentNullException.ThrowIfNull(lines);
    return new AccessTagEffectResponse(lines.Select(l => LineOf(l, l.Text, 1)).ToList());
  }

  /// <summary>The lines summed over documents.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="counts"/> is null.</exception>
  public static AccessTagEffectResponse ForMany(IReadOnlyList<AccessTagEffectCount> counts)
  {
    ArgumentNullException.ThrowIfNull(counts);
    return new AccessTagEffectResponse(counts.Select(c => LineOf(c.Line, c.Text, c.Documents)).ToList());
  }

  /// <summary>Returns the JSON name of <paramref name="kind"/>.</summary>
  public static string KindName(AccessTagEffectKind kind) => kind switch
  {
    AccessTagEffectKind.CallerLosesSight => "caller_loses_sight",
    AccessTagEffectKind.CallerLoses => "caller_loses",
    AccessTagEffectKind.Gets => "gets",
    AccessTagEffectKind.AlreadyHas => "already_has",
    AccessTagEffectKind.Loses => "loses",
    AccessTagEffectKind.Keeps => "keeps",
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown effect kind."),
  };

  private static AccessTagEffectLineResponse LineOf(AccessTagEffectLine line, string text, int documents) =>
    new(KindName(line.Kind), text, line.AboutCaller, line.GroupName, line.Level is { } level ? AccessLevelNames.Of(level) : null, documents);
}