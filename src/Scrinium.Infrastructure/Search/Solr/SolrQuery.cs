using System.Text;

namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>Builds Solr query strings with all user- and identity-supplied values escaped.</summary>
public static class SolrQuery
{
  /// <summary>The Solr field holding the document kind.</summary>
  public const string DocTypeField = "doc_type";

  /// <summary>The Solr field holding the security tokens.</summary>
  public const string AccessTokensField = "allowed_access_tokens";

  private const string SpecialCharacters = "+-&|!(){}[]^\"~*?:\\/";

  /// <summary>Escapes every Lucene/Solr special character and whitespace in a single term.</summary>
  /// <param name="term">The raw term.</param>
  /// <returns>The escaped term.</returns>
  public static string EscapeTerm(string term)
  {
    ArgumentNullException.ThrowIfNull(term);

    StringBuilder builder = new(term.Length * 2);
    foreach (char c in term)
    {
      if (SpecialCharacters.Contains(c, StringComparison.Ordinal) || char.IsWhiteSpace(c))
      {
        builder.Append('\\');
      }

      builder.Append(c);
    }

    return builder.ToString();
  }

  /// <summary>Wraps a value in double quotes, escaping backslashes and quotes inside it.</summary>
  /// <param name="value">The raw value.</param>
  /// <returns>A quoted Solr phrase.</returns>
  public static string Quote(string value)
  {
    ArgumentNullException.ThrowIfNull(value);
    return "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
  }

  /// <summary>
  /// Builds the main query: every whitespace-separated word of <paramref name="userQuery"/>
  /// must match <paramref name="field"/>. A blank query matches all documents.
  /// </summary>
  public static string BuildFieldQuery(string field, string? userQuery)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(field);

    string[] words = (userQuery ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    if (words.Length == 0)
    {
      return "*:*";
    }

    return $"{field}:({string.Join(" AND ", words.Select(EscapeTerm))})";
  }

  /// <summary>Builds the security filter query, or <c>null</c> when there are no usable tokens.</summary>
  public static string? BuildAccessFilter(IEnumerable<string>? tokens)
  {
    List<string> quoted = (tokens ?? [])
      .Where(t => !string.IsNullOrWhiteSpace(t))
      .Distinct(StringComparer.Ordinal)
      .Select(Quote)
      .ToList();

    return quoted.Count == 0 ? null : $"{AccessTokensField}:({string.Join(" OR ", quoted)})";
  }

  /// <summary>Builds the relative <c>select</c> URL with each parameter URL-encoded.</summary>
  public static string BuildSelectUrl(string query, IEnumerable<string> filterQueries)
  {
    ArgumentNullException.ThrowIfNull(query);
    ArgumentNullException.ThrowIfNull(filterQueries);

    StringBuilder url = new("select?wt=json&q=");
    url.Append(Uri.EscapeDataString(query));
    foreach (string fq in filterQueries)
    {
      url.Append("&fq=").Append(Uri.EscapeDataString(fq));
    }

    return url.ToString();
  }
}