using System.Text;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>
/// Turns a snippet from Solr's highlighter into plain and matching parts. Solr marks each match with
/// <see cref="MatchStart"/> and <see cref="MatchEnd"/>, private-use characters that
/// <see cref="SolrSheetDocument"/> strips from indexed text, so they can only be markers.
/// </summary>
public static class SearchSnippet
{
  /// <summary>The marker before a match (<c>hl.tag.pre</c>), U+E000.</summary>
  public const char MatchStart = '\uE000';

  /// <summary>The marker after a match (<c>hl.tag.post</c>), U+E001.</summary>
  public const char MatchEnd = '\uE001';

  /// <summary>
  /// Splits a highlighted snippet into parts, in order, without the markers. Empty parts are left out;
  /// a missing end marker ends the match at the end of the text.
  /// </summary>
  /// <param name="highlighted">The snippet as Solr returns it.</param>
  /// <returns>The parts; empty for an empty snippet.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="highlighted"/> is null.</exception>
  public static IReadOnlyList<SearchSnippetPart> Parse(string highlighted)
  {
    ArgumentNullException.ThrowIfNull(highlighted);

    List<SearchSnippetPart> parts = [];
    StringBuilder current = new();
    bool inMatch = false;
    foreach (char c in highlighted)
    {
      if (c is MatchStart or MatchEnd)
      {
        Flush(parts, current, inMatch);
        inMatch = c == MatchStart;
        continue;
      }

      current.Append(c);
    }

    Flush(parts, current, inMatch);
    return parts;
  }

  /// <summary>Removes both markers from <paramref name="text"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
  public static string StripMarkers(string text)
  {
    ArgumentNullException.ThrowIfNull(text);
    return text.Replace(MatchStart.ToString(), string.Empty, StringComparison.Ordinal)
      .Replace(MatchEnd.ToString(), string.Empty, StringComparison.Ordinal);
  }

  private static void Flush(List<SearchSnippetPart> parts, StringBuilder current, bool match)
  {
    if (current.Length > 0)
    {
      parts.Add(new SearchSnippetPart(current.ToString(), match));
      current.Clear();
    }
  }
}