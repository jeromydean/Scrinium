using System.Text;

namespace Scrinium.Client.ViewModels;

/// <summary>A piece of a facts line (UI-46): plain text, or a value that filters the search when clicked.</summary>
/// <param name="Text">The text, with the separators around it when it is plain.</param>
/// <param name="Link">What a click filters by; <c>null</c> for plain text.</param>
public sealed record DetailPart(string Text, FilterLink? Link = null)
{
  private const string Separator = " · ";

  /// <summary>Joins facts with " · " into as few pieces as possible: neighbouring plain facts and their separators become one.</summary>
  /// <param name="facts">The facts in order.</param>
  /// <exception cref="ArgumentNullException"><paramref name="facts"/> is null.</exception>
  public static IReadOnlyList<DetailPart> Join(IEnumerable<DetailPart> facts)
  {
    ArgumentNullException.ThrowIfNull(facts);
    List<DetailPart> parts = [];
    StringBuilder plain = new();
    bool isFirst = true;
    foreach (DetailPart fact in facts)
    {
      if (!isFirst)
      {
        plain.Append(Separator);
      }

      isFirst = false;
      if (fact.Link is null)
      {
        plain.Append(fact.Text);
        continue;
      }

      if (plain.Length > 0)
      {
        parts.Add(new DetailPart(plain.ToString()));
        plain.Clear();
      }

      parts.Add(fact);
    }

    if (plain.Length > 0)
    {
      parts.Add(new DetailPart(plain.ToString()));
    }

    return parts;
  }

  /// <summary>The whole line as text.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="parts"/> is null.</exception>
  public static string TextOf(IEnumerable<DetailPart> parts)
  {
    ArgumentNullException.ThrowIfNull(parts);
    return string.Concat(parts.Select(p => p.Text));
  }
}