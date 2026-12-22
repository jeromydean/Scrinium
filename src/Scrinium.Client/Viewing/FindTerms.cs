using System.Text;

namespace Scrinium.Client.Viewing;

/// <summary>
/// Picks the words and phrases find in the document marks on the page (UI-18) out of a search query:
/// each word and each quoted phrase. Operators (<c>AND</c>, <c>OR</c>, <c>NOT</c>, <c>+</c>), grouping
/// parentheses and <c>*</c> are dropped, and so are words left out with <c>-</c> or <c>NOT</c>. The
/// viewer marks them case- and accent-insensitively.
/// </summary>
public static class FindTerms
{
  /// <summary>Returns the terms to mark, in query order, each once (case ignored).</summary>
  /// <param name="query">The search query; <c>null</c> or blank gives none.</param>
  public static IReadOnlyList<string> Parse(string? query)
  {
    if (string.IsNullOrWhiteSpace(query))
    {
      return [];
    }

    List<string> terms = [];
    bool leaveOutNext = false;
    int i = 0;
    while (i < query.Length)
    {
      char c = query[i];
      if (char.IsWhiteSpace(c))
      {
        i++;
        continue;
      }

      if (c == '-' && i + 1 < query.Length && query[i + 1] == '"')
      {
        leaveOutNext = true;
        i++;
        continue;
      }

      if (c == '"')
      {
        int end = query.IndexOf('"', i + 1);
        string phrase = end < 0 ? query[(i + 1)..] : query[(i + 1)..end];
        i = end < 0 ? query.Length : end + 1;
        Add(terms, CollapseSpaces(phrase.Replace("*", string.Empty, StringComparison.Ordinal)), ref leaveOutNext);
        continue;
      }

      int start = i;
      while (i < query.Length && !char.IsWhiteSpace(query[i]) && query[i] != '"')
      {
        i++;
      }

      string word = query[start..i].Trim('(', ')');
      if (word is "AND" or "OR")
      {
        continue;
      }

      if (word == "NOT")
      {
        leaveOutNext = true;
        continue;
      }

      if (word.StartsWith('-'))
      {
        continue;
      }

      Add(terms, word.TrimStart('+').Replace("*", string.Empty, StringComparison.Ordinal).Trim('(', ')'), ref leaveOutNext);
    }

    return terms;
  }

  private static void Add(List<string> terms, string term, ref bool leaveOut)
  {
    if (term.Length == 0)
    {
      return;
    }

    if (leaveOut)
    {
      leaveOut = false;
      return;
    }

    if (!terms.Contains(term, StringComparer.OrdinalIgnoreCase))
    {
      terms.Add(term);
    }
  }

  private static string CollapseSpaces(string text)
  {
    StringBuilder result = new(text.Length);
    foreach (string part in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
    {
      if (result.Length > 0)
      {
        result.Append(' ');
      }

      result.Append(part);
    }

    return result.ToString();
  }
}