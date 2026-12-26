using System.Text;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// What a search box text asks to find on a page, without what it leaves out (SEARCH-24). It reads the rewritten text
/// (<see cref="OpenSearchMainQuery.Rewrite"/>) by the rules of Lucene's <c>SimpleQueryParser</c>, which is behind
/// <c>simple_query_string</c>: a <c>-</c> negates only the word, phrase or group directly after it, two cancel out, an
/// unclosed quote or parenthesis is ignored, and <c>\</c> escapes the next character.
/// </summary>
/// <param name="PageText">
/// The words, phrases and prefixes to look for on the pages, as <c>simple_query_string</c> text without operators or
/// parentheses; <c>null</c> when there are none (a blank text, or one that only leaves words out).
/// </param>
/// <param name="TogetherWords">
/// The words that rank a bundle higher when one page has them all; empty when there are fewer than two, when the text is one
/// phrase (which is on one page anyway) and when it offers a choice with <c>OR</c>. Prefixes aren't words and are left out.
/// </param>
public sealed record SearchQueryTerms(string? PageText, IReadOnlyList<string> TogetherWords)
{
  private const string TokenEnds = "\"|+()";

  /// <summary>Reads the text typed in the search box.</summary>
  public static SearchQueryTerms Parse(string? userQuery)
  {
    if (string.IsNullOrWhiteSpace(userQuery))
    {
      return new SearchQueryTerms(null, []);
    }

    Reader reader = new();
    reader.Read(OpenSearchMainQuery.Rewrite(userQuery));
    List<string> words = reader.Words.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    bool isOnePhrase = reader.Items.Count == 1 && reader.HasPhrase;
    return new SearchQueryTerms(
      reader.Items.Count == 0 ? null : string.Join(' ', reader.Items),
      words.Count < 2 || isOnePhrase || reader.HasOr ? [] : words);
  }

  private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r';

  // Returns the text without its escaping backslashes.
  private static string Unescape(string text)
  {
    StringBuilder result = new(text.Length);
    bool escaped = false;
    foreach (char c in text)
    {
      if (!escaped && c == '\\')
      {
        escaped = true;
        continue;
      }

      escaped = false;
      result.Append(c);
    }

    return result.ToString();
  }

  // Where the first unescaped closing character is, from start on; -1 when it is missing. Nested groups are skipped over.
  private static int FindClose(string text, int start, char close, char? open)
  {
    int depth = 0;
    for (int i = start; i < text.Length; i++)
    {
      if (text[i] == '\\')
      {
        i++;
      }
      else if (text[i] == open)
      {
        depth++;
      }
      else if (text[i] == close && depth-- == 0)
      {
        return i;
      }
    }

    return -1;
  }

  // Collects what isn't negated, in order.
  private sealed class Reader
  {
    public List<string> Items { get; } = [];

    public List<string> Words { get; } = [];

    public bool HasPhrase { get; private set; }

    public bool HasOr { get; private set; }

    public void Read(string text)
    {
      bool negated = false;
      int index = 0;
      while (index < text.Length)
      {
        char c = text[index];
        if (c == '-')
        {
          negated = !negated;
          index++;
          continue;
        }

        if (c == '(' && FindClose(text, index + 1, ')', '(') is int groupEnd and >= 0)
        {
          if (!negated)
          {
            Read(text[(index + 1)..groupEnd]);
          }

          index = groupEnd + 1;
        }
        else if (c == '"' && FindClose(text, index + 1, '"', null) is int phraseEnd and >= 0)
        {
          AddPhrase(text[(index + 1)..phraseEnd], negated);
          index = phraseEnd + 1;
        }
        else if (IsSpace(c) || TokenEnds.Contains(c, StringComparison.Ordinal))
        {
          HasOr |= c == '|';
          index++;
        }
        else
        {
          int end = EndOfToken(text, index);
          if (!negated)
          {
            AddToken(text[index..end]);
          }

          index = end;
        }

        // Only the item directly after a "-" is negated.
        negated = false;
      }
    }

    private static int EndOfToken(string text, int start)
    {
      int index = start;
      while (index < text.Length && !IsSpace(text[index]) && !TokenEnds.Contains(text[index], StringComparison.Ordinal))
      {
        index += text[index] == '\\' ? 2 : 1;
      }

      return Math.Min(index, text.Length);
    }

    private void AddPhrase(string phrase, bool negated)
    {
      if (negated || string.IsNullOrWhiteSpace(phrase))
      {
        return;
      }

      HasPhrase = true;
      Items.Add('"' + phrase + '"');
      Words.AddRange(Unescape(phrase).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private void AddToken(string token)
    {
      string word = Unescape(token);
      if (word.Length == 0)
      {
        // A lone backslash at the end of the text.
        return;
      }

      Items.Add(token);
      bool isPrefix = token.Length > 1 && token[^1] == '*' && token[^2] != '\\';
      if (!isPrefix)
      {
        Words.Add(word);
      }
    }
  }
}