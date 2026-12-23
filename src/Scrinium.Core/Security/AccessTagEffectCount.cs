namespace Scrinium.Core.Security;

/// <summary>An effect line summed over several documents (bulk tagging).</summary>
/// <param name="Line">The line.</param>
/// <param name="Documents">On how many documents it happens.</param>
public sealed record AccessTagEffectCount(AccessTagEffectLine Line, int Documents)
{
  /// <summary>The summed text, e.g. "Coding gets Write on 38 documents".</summary>
  public string Text => Line.TextFor(Documents);
}