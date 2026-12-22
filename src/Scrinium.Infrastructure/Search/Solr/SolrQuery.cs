using System.Globalization;
using System.Text;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>Builds Solr query strings with all user- and identity-supplied values escaped.</summary>
public static class SolrQuery
{
  /// <summary>The Solr unique key field.</summary>
  public const string IdField = "id";

  /// <summary>The Solr field holding a bundle's document number (on the bundle document and every sheet of the bundle).</summary>
  public const string DocNumberField = "doc_number";

  /// <summary>The Solr field holding the text of a sheet's page (every sheet whose text is known), as <c>text_en</c>.</summary>
  public const string PageTextField = "page_text";

  /// <summary>Where <see cref="PageTextField"/> came from: <see cref="TextSourceTextLayer"/> or <see cref="TextSourceOcr"/> (ING-3).</summary>
  public const string TextSourceField = "text_source";

  /// <summary><see cref="TextSourceField"/> value for text from a PDF page's text layer.</summary>
  public const string TextSourceTextLayer = "text_layer";

  /// <summary><see cref="TextSourceField"/> value for text read by OCR.</summary>
  public const string TextSourceOcr = "ocr";

  /// <summary>The Solr field holding a sheet's source file id.</summary>
  public const string SourceFileIdField = "source_file_id";

  /// <summary>The Solr field holding a sheet's page or frame index in its source file.</summary>
  public const string SourceIndexField = "source_index";

  /// <summary>The Solr field holding when a sheet was uploaded.</summary>
  public const string UploadedAtField = "uploaded_at";

  /// <summary>The Solr field holding the subject of the user who uploaded a sheet.</summary>
  public const string UploadedByField = "uploaded_by";

  /// <summary>The Solr field holding the source file's name, analyzed as <c>text_filename</c>.</summary>
  public const string FileNameField = "file_name";

  /// <summary>The Solr field holding the file name's lowercase extension without the dot.</summary>
  public const string FileExtField = "file_ext";

  /// <summary>The Solr field holding the original file's content type.</summary>
  public const string ContentTypeField = "content_type";

  /// <summary>The Solr field holding the original file's size in bytes.</summary>
  public const string FileSizeField = "file_size";

  /// <summary>The Solr field holding the file's title metadata.</summary>
  public const string FileTitleField = "file_title";

  /// <summary>The Solr field holding the file's author metadata.</summary>
  public const string FileAuthorField = "file_author";

  /// <summary>The Solr field holding the file's subject metadata.</summary>
  public const string FileSubjectField = "file_subject";

  /// <summary>The Solr field holding the file's keywords (multi-valued).</summary>
  public const string FileKeywordsField = "file_keywords";

  /// <summary>The Solr field holding when the file was created, from its metadata.</summary>
  public const string FileCreatedField = "file_created";

  /// <summary>The Solr field holding when the file was last modified, from its metadata.</summary>
  public const string FileModifiedField = "file_modified";

  /// <summary>The Solr field holding the application that created the file.</summary>
  public const string FileCreatorAppField = "file_creator_app";

  /// <summary>The Solr field holding every file metadata pair as <c>key=value</c> (multi-valued, exact).</summary>
  public const string FileMetaField = "file_meta";

  /// <summary>The Solr field holding every file metadata value as words (multi-valued).</summary>
  public const string FileMetaTextField = "file_meta_text";

  /// <summary>The Solr field holding a sheet's sparse position in its bundle.</summary>
  public const string PositionField = "position";

  /// <summary>The Solr field holding a sheet's id (the <c>id</c> field is <c>bundleId!sheetId</c>).</summary>
  public const string SheetIdField = "sheet_id";

  /// <summary>The Solr field holding when a bundle was created (bundle documents only).</summary>
  public const string CreatedAtField = "created_at";

  /// <summary>The Solr field holding the document kind.</summary>
  public const string DocTypeField = "doc_type";

  /// <summary>The Solr field holding the security tokens (set on bundle documents only).</summary>
  public const string AccessTokensField = "allowed_access_tokens";

  /// <summary>The Solr field holding the bundle id, on the bundle document and on each of its sheets.</summary>
  public const string BundleIdField = "bundle_id";

  private const string BundleJoinPrefix = "{!join from=" + BundleIdField + " to=" + BundleIdField + "}";

  // Solr date math: "the end of that day" is the start of the day plus one day, excluded.
  private const string DateFormat = "yyyy-MM-dd'T00:00:00Z'";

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
  public static string? BuildAccessFilter(IEnumerable<string>? tokens) => BuildAnyOfFilter(AccessTokensField, tokens ?? []);

  /// <summary>
  /// Builds the security filter that keeps the documents of bundles that grant one of the tokens: it
  /// finds the bundle documents matching <see cref="BuildAccessFilter"/> (only they carry tokens) and
  /// joins their <see cref="BundleIdField"/> to every document's. Returns <c>null</c> when there are no
  /// usable tokens.
  /// </summary>
  public static string? BuildBundleAccessFilter(IEnumerable<string>? tokens) => BuildBundleJoinFilter(AccessTokensField, tokens ?? []);

  /// <summary>
  /// Builds a filter keeping the documents whose bundle document's <paramref name="field"/> has any of
  /// <paramref name="values"/> (quoted): <c>{!join from=bundle_id to=bundle_id}field:("a" OR "b")</c>.
  /// For fields set on bundle documents only. Returns <c>null</c> when there are no usable values.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="field"/> is blank.</exception>
  /// <exception cref="ArgumentNullException"><paramref name="values"/> is null.</exception>
  public static string? BuildBundleJoinFilter(string field, IEnumerable<string> values)
  {
    string? filter = BuildAnyOfFilter(field, values);
    return filter is null ? null : BundleJoinPrefix + filter;
  }

  /// <summary>
  /// Builds <c>field:("a" OR "b")</c> with every value quoted, blank values dropped and duplicates
  /// removed, or <c>null</c> when no value is left.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="field"/> is blank.</exception>
  /// <exception cref="ArgumentNullException"><paramref name="values"/> is null.</exception>
  public static string? BuildAnyOfFilter(string field, IEnumerable<string> values)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(field);
    ArgumentNullException.ThrowIfNull(values);

    List<string> quoted = values
      .Where(v => !string.IsNullOrWhiteSpace(v))
      .Distinct(StringComparer.Ordinal)
      .Select(Quote)
      .ToList();

    return quoted.Count == 0 ? null : $"{field}:({string.Join(" OR ", quoted)})";
  }

  /// <summary>Builds <c>field:(1 OR 2)</c> for whole numbers, or <c>null</c> when there are none.</summary>
  /// <exception cref="ArgumentException"><paramref name="field"/> is blank.</exception>
  /// <exception cref="ArgumentNullException"><paramref name="numbers"/> is null.</exception>
  public static string? BuildNumberFilter(string field, IEnumerable<long> numbers)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(field);
    ArgumentNullException.ThrowIfNull(numbers);

    List<string> values = numbers.Distinct().Select(n => n.ToString(CultureInfo.InvariantCulture)).ToList();
    return values.Count == 0 ? null : $"{field}:({string.Join(" OR ", values)})";
  }

  /// <summary>
  /// Builds a filter matching exact metadata pairs, <c>field:("k=v1" OR "k=v2")</c> (see
  /// <see cref="MetadataPairs"/>), or <c>null</c> when there are none.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="field"/> is blank, or a key breaks the key rules.</exception>
  /// <exception cref="ArgumentNullException"><paramref name="pairs"/> is null.</exception>
  public static string? BuildPairFilter(string field, IEnumerable<MetadataEntry> pairs)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(field);
    ArgumentNullException.ThrowIfNull(pairs);

    List<string> quoted = pairs
      .Select(p => MetadataPairs.Encode(p.Key, p.Value))
      .Distinct(StringComparer.Ordinal)
      .Select(Quote)
      .ToList();

    return quoted.Count == 0 ? null : $"{field}:({string.Join(" OR ", quoted)})";
  }

  /// <summary>
  /// Builds a date range over whole UTC days: from the start of <paramref name="from"/> to the end of
  /// <paramref name="to"/> (both inclusive), e.g. <c>field:[2024-01-01T00:00:00Z TO 2024-01-31T00:00:00Z+1DAY}</c>.
  /// A missing side is open (<c>*</c>). Returns <c>null</c> when both are missing.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="field"/> is blank.</exception>
  public static string? BuildDayRangeFilter(string field, DateOnly? from, DateOnly? to)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(field);

    if (from is null && to is null)
    {
      return null;
    }

    string lower = from is DateOnly fromDay ? fromDay.ToString(DateFormat, CultureInfo.InvariantCulture) : "*";
    string upper = to is DateOnly toDay ? toDay.ToString(DateFormat, CultureInfo.InvariantCulture) + "+1DAY}" : "*]";
    return $"{field}:[{lower} TO {upper}";
  }

  /// <summary>
  /// Tags a filter, <c>{!tag=name}filter</c>, so a facet can exclude it later
  /// (<c>{!ex=name}</c>). The filter must not start with local parameters of its own.
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="tag"/> isn't letters and digits only, or <paramref name="filter"/> is blank.</exception>
  public static string Tag(string tag, string filter)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(tag);
    ArgumentException.ThrowIfNullOrWhiteSpace(filter);

    if (!tag.All(char.IsAsciiLetterOrDigit))
    {
      throw new ArgumentException("A tag must be ASCII letters and digits only.", nameof(tag));
    }

    return "{!tag=" + tag + "}" + filter;
  }

  /// <summary>
  /// Builds the main query like <see cref="BuildFieldsQuery"/>, and when the whole query is one whole
  /// number from 1 to <see cref="long.MaxValue"/>, also matches it as a document number:
  /// <c>... OR doc_number:10423</c>.
  /// </summary>
  /// <exception cref="ArgumentException">A field is blank, or there are no fields.</exception>
  /// <exception cref="ArgumentNullException"><paramref name="fields"/> is null.</exception>
  public static string BuildFieldsQueryWithNumber(IReadOnlyCollection<string> fields, string numberField, string? userQuery)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(numberField);

    string query = BuildFieldsQuery(fields, userQuery);
    string[] words = SplitWords(userQuery);
    if (words.Length == 1
      && long.TryParse(words[0], NumberStyles.None, CultureInfo.InvariantCulture, out long number)
      && number >= 1)
    {
      query += $" OR {numberField}:{number.ToString(CultureInfo.InvariantCulture)}";
    }

    return query;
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
  /// <param name="extraParameters">More parameters (e.g. highlighting), appended in order; names and values are URL-encoded.</param>
  public static string BuildSelectUrl(
    string query,
    IEnumerable<string> filterQueries,
    int? start = null,
    int? rows = null,
    string? sort = null,
    string? fieldList = null,
    IEnumerable<KeyValuePair<string, string>>? extraParameters = null)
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

    foreach (KeyValuePair<string, string> parameter in extraParameters ?? [])
    {
      url.Append('&').Append(Uri.EscapeDataString(parameter.Key)).Append('=').Append(Uri.EscapeDataString(parameter.Value));
    }

    return url.ToString();
  }
}