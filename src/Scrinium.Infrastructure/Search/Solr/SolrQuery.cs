using System.Globalization;
using System.Text;

namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>Builds Solr query strings with all user- and identity-supplied values escaped.</summary>
public static class SolrQuery
{
  /// <summary>The Solr unique key field.</summary>
  public const string IdField = "id";

  /// <summary>The Solr field holding a bundle's document number (root sheets only).</summary>
  public const string DocNumberField = "doc_number";

  /// <summary>The Solr field holding the text of a sheet's page (every sheet whose text is known).</summary>
  public const string PageTextField = "page_text";

  /// <summary>The Solr field holding a sheet's position in its bundle.</summary>
  public const string SequenceNumberField = "sequence_number";

  /// <summary>The Solr field holding the document kind.</summary>
  public const string DocTypeField = "doc_type";

  /// <summary>The Solr field holding the security tokens (set on root sheets only).</summary>
  public const string AccessTokensField = "allowed_access_tokens";

  /// <summary>The Solr field holding the id of a sheet's root sheet (a root's own id for a root).</summary>
  public const string RootIdField = "root_id";

  private const string RootJoinPrefix = "{!join from=id to=" + RootIdField + "}";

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

    return BuildFieldsQuery([field], userQuery);
  }

  /// <summary>
  /// Builds the main query over several fields: every whitespace-separated word of
  /// <paramref name="userQuery"/> must match within one of <paramref name="fields"/>, e.g.
  /// <c>name:(a AND b) OR page_text:(a AND b)</c>. Words split across fields don't match. A blank
  /// query matches all documents.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="fields"/> is null.</exception>
  /// <exception cref="ArgumentException"><paramref name="fields"/> is empty or has a blank field.</exception>
  public static string BuildFieldsQuery(IReadOnlyCollection<string> fields, string? userQuery)
  {
    ArgumentNullException.ThrowIfNull(fields);
    if (fields.Count == 0)
    {
      throw new ArgumentException("At least one field is required.", nameof(fields));
    }

    if (fields.Any(string.IsNullOrWhiteSpace))
    {
      throw new ArgumentException("A field name cannot be blank.", nameof(fields));
    }

    string[] words = SplitWords(userQuery);
    if (words.Length == 0)
    {
      return "*:*";
    }

    string terms = string.Join(" AND ", words.Select(EscapeTerm));
    return string.Join(" OR ", fields.Select(field => $"{field}:({terms})"));
  }

  private static string[] SplitWords(string? userQuery) =>
    (userQuery ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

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

  /// <summary>
  /// Builds the security filter that keeps sheets whose root sheet grants one of the tokens: it finds
  /// the roots matching <see cref="BuildAccessFilter"/> and joins their <c>id</c> to every sheet's
  /// <see cref="RootIdField"/>. Returns <c>null</c> when there are no usable tokens.
  /// </summary>
  public static string? BuildRootAccessFilter(IEnumerable<string>? tokens)
  {
    string? accessFilter = BuildAccessFilter(tokens);
    return accessFilter is null ? null : RootJoinPrefix + accessFilter;
  }

  /// <summary>
  /// Builds a query matching the documents with any of <paramref name="ids"/>, each quoted, or
  /// <c>null</c> when there are no usable ids.
  /// </summary>
  public static string? BuildIdQuery(IEnumerable<string> ids)
  {
    ArgumentNullException.ThrowIfNull(ids);

    List<string> quoted = ids
      .Where(id => !string.IsNullOrWhiteSpace(id))
      .Distinct(StringComparer.Ordinal)
      .Select(Quote)
      .ToList();

    return quoted.Count == 0 ? null : $"{IdField}:({string.Join(" OR ", quoted)})";
  }

  /// <summary>Builds the relative <c>select</c> URL with each parameter URL-encoded.</summary>
  /// <param name="query">The main query (<c>q</c>).</param>
  /// <param name="filterQueries">The filter queries (<c>fq</c>), one parameter each.</param>
  /// <param name="start">The number of documents to skip (<c>start</c>); omitted when <c>null</c>.</param>
  /// <param name="rows">The most documents to return (<c>rows</c>); omitted when <c>null</c>.</param>
  /// <param name="sort">The sort order (<c>sort</c>); omitted when <c>null</c>.</param>
  /// <param name="fieldList">The fields to return (<c>fl</c>); omitted when <c>null</c>.</param>
  public static string BuildSelectUrl(
    string query,
    IEnumerable<string> filterQueries,
    int? start = null,
    int? rows = null,
    string? sort = null,
    string? fieldList = null)
  {
    ArgumentNullException.ThrowIfNull(query);
    ArgumentNullException.ThrowIfNull(filterQueries);

    StringBuilder url = new("select?wt=json&q=");
    url.Append(Uri.EscapeDataString(query));
    foreach (string fq in filterQueries)
    {
      url.Append("&fq=").Append(Uri.EscapeDataString(fq));
    }

    if (start is int startValue)
    {
      url.Append("&start=").Append(startValue.ToString(CultureInfo.InvariantCulture));
    }

    if (rows is int rowsValue)
    {
      url.Append("&rows=").Append(rowsValue.ToString(CultureInfo.InvariantCulture));
    }

    if (sort is not null)
    {
      url.Append("&sort=").Append(Uri.EscapeDataString(sort));
    }

    if (fieldList is not null)
    {
      url.Append("&fl=").Append(Uri.EscapeDataString(fieldList));
    }

    return url.ToString();
  }
}