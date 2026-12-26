using System.Globalization;
using System.Text.Json.Nodes;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// The OpenSearch index's settings and mapping: the fields of <see cref="OpenSearchSheetDocument"/> and <see cref="OpenSearchBundleDocument"/>. The
/// mapping is <c>"dynamic": "strict"</c> (an unknown field is an error, not a guess) and requires routing
/// on every write, so a bundle's sheets and its entry always share a shard (the collapse needs that).
/// </summary>
/// <remarks>
/// The <c>standard</c>, file name and barcode fields drop English stop words from query text (but not when
/// indexing). <c>simple_query_string</c> requires every word in at least one field, and
/// <see cref="PageTextAnalyzer"/> removes "the" from <c>page_text</c>; without the same in the other fields "the invoice" would demand
/// "the" in a file name or title and miss a page that reads "the invoice". The cost: a stop word alone
/// can't find a file name.
/// </remarks>
public static class OpenSearchMapping
{
  /// <summary>
  /// The analyzer for file names. It splits a file name at whitespace, <c>.</c>, <c>_</c>, <c>-</c>,
  /// parentheses and brackets, then lowercases and folds accents: <c>Invoice_2024-03.pdf</c> becomes
  /// <c>invoice</c>, <c>2024</c>, <c>03</c>, <c>pdf</c>.
  /// </summary>
  public const string FileNameAnalyzer = "text_filename";

  /// <summary>The pattern <see cref="FileNameAnalyzer"/> splits at.</summary>
  public const string FileNamePattern = """[\s._\-()\[\]]+""";

  /// <summary>
  /// The deepest page a search may reach (<c>from + size</c>): the API's largest offset (10,000) plus its
  /// largest limit (100). OpenSearch's default <c>index.max_result_window</c> is 10,000.
  /// </summary>
  public const int MaxResultWindow = 10_100;

  /// <summary>
  /// The most matching sheets one bundle's <c>inner_hits</c> may list (<c>index.max_inner_result_window</c>,
  /// default 100): the API's largest <c>pages</c>, which the viewer asks for to find in a document.
  /// </summary>
  public const int MaxInnerResultWindow = 1000;

  /// <summary>
  /// The positions between two pages in <see cref="OpenSearchFields.BundleTextField"/> (SEARCH-24): more than
  /// <see cref="OpenSearchBundleQuery.TogetherSlop"/>, so words on two pages never count as close together.
  /// </summary>
  public const int PageGap = 2_100;

  /// <summary>The query-time analyzer of the <c>standard</c> fields: <c>standard</c> with English stop words.</summary>
  public const string StandardSearchAnalyzer = "standard_search";

  /// <summary>The query-time analyzer of file names: <see cref="FileNameAnalyzer"/> plus English stop words.</summary>
  public const string FileNameSearchAnalyzer = "text_filename_search";

  /// <summary>
  /// The analyzer of page text, for indexing and query text alike: OpenSearch's built-in <c>english</c>
  /// analyzer (possessives, lowercase, English stop words, Porter stemming) rebuilt as a custom analyzer
  /// with accent folding after the lowercase step. The folding keeps the original token beside the folded
  /// one, so <c>zoe</c> finds "Zoë", and a search for <c>Zoë</c> matches both tokens of an exact spelling
  /// and ranks it above "Zoe".
  /// </summary>
  public const string PageTextAnalyzer = "page_text_english";

  /// <summary>
  /// The normalizer of the sort keywords (<see cref="OpenSearchFields.SortTitleField"/>,
  /// <see cref="OpenSearchFields.SortAuthorField"/>): lowercase, then fold accents, so "Ångström" sorts
  /// before "apple" and "Banana" sorts after both.
  /// </summary>
  public const string SortNormalizer = "sort_normalizer";

  /// <summary>
  /// The analyzer of <see cref="OpenSearchFields.BarcodesField"/>: the whole value as one lowercase token, so only the whole
  /// value or its beginning matches. A <c>keyword</c> field would do the same, but can't drop stop words from query text (see the remarks).
  /// </summary>
  public const string BarcodeAnalyzer = "barcode";

  /// <summary>The query-time analyzer of barcodes: <see cref="BarcodeAnalyzer"/> without a word that is an English stop word.</summary>
  public const string BarcodeSearchAnalyzer = "barcode_search";

  private const string FileNameTokenizer = "filename_tokenizer";

  private const string EnglishStopFilter = "english_stop";

  private const string EnglishStemmerFilter = "english_stemmer";

  private const string EnglishPossessiveStemmerFilter = "english_possessive_stemmer";

  private const string PageTextFoldingFilter = "page_text_asciifolding";

  /// <summary>The mapping of each field: its OpenSearch type and, for text, its analyzers.</summary>
  public static IReadOnlyList<OpenSearchFieldMapping> Fields { get; } =
  [
    Keyword(OpenSearchFields.IdField),
    Keyword(OpenSearchFields.BundleIdField),
    Keyword(OpenSearchFields.EntryKindField),
    Keyword(OpenSearchFields.SheetIdField),
    new(OpenSearchFields.PositionField, "long"),
    Keyword(OpenSearchFields.SourceFileIdField),
    new(OpenSearchFields.SourceIndexField, "integer"),
    new(OpenSearchFields.DocNumberField, "long"),
    new(OpenSearchFields.PageTextField, "text", PageTextAnalyzer),
    new(OpenSearchFields.BundleTextField, "text", PageTextAnalyzer, PositionIncrementGap: PageGap),
    new(OpenSearchFields.BarcodesField, "text", BarcodeAnalyzer, BarcodeSearchAnalyzer),
    new(OpenSearchFields.TitleField, "text", PageTextAnalyzer),
    new(OpenSearchFields.SortTitleField, "keyword", Normalizer: SortNormalizer),
    new(OpenSearchFields.SortAuthorField, "keyword", Normalizer: SortNormalizer),
    Keyword(OpenSearchFields.FileTypeField),
    new(OpenSearchFields.PageCountField, "integer"),
    Keyword(OpenSearchFields.DocumentTypeField),
    Keyword(OpenSearchFields.TagsField),
    Keyword(OpenSearchFields.StatusField),
    Keyword(OpenSearchFields.AssignedToField),
    new(OpenSearchFields.DocumentDateField, "date"),
    new(OpenSearchFields.DueDateField, "date"),
    new(OpenSearchFields.ExpiresDateField, "date"),
    Keyword(OpenSearchFields.TextSourceField),
    Keyword(OpenSearchFields.AccessTokensField),
    new(OpenSearchFields.UploadedAtField, "date"),
    Keyword(OpenSearchFields.UploadedByField),
    new(OpenSearchFields.FileNameField, "text", FileNameAnalyzer, FileNameSearchAnalyzer),
    Keyword(OpenSearchFields.FileExtField),
    Keyword(OpenSearchFields.ContentTypeField),
    new(OpenSearchFields.FileSizeField, "long"),
    StandardText(OpenSearchFields.FileTitleField),
    StandardText(OpenSearchFields.FileAuthorField),
    StandardText(OpenSearchFields.FileSubjectField),
    StandardText(OpenSearchFields.FileKeywordsField),
    new(OpenSearchFields.FileCreatedField, "date"),
    new(OpenSearchFields.FileModifiedField, "date"),
    Keyword(OpenSearchFields.FileCreatorAppField),
    Keyword(OpenSearchFields.FileMetaField),
    StandardText(OpenSearchFields.FileMetaTextField),
  ];

  /// <summary>
  /// The <c>mappings</c> object: strict, routing required, every field of <see cref="Fields"/>, and the bundle text left
  /// out of <c>_source</c> (it repeats the sheets' page texts, which are stored with the sheets).
  /// </summary>
  public static JsonObject BuildMappings()
  {
    JsonObject properties = new();
    foreach (OpenSearchFieldMapping field in Fields)
    {
      properties[field.Name] = field.ToJson();
    }

    return new JsonObject
    {
      ["dynamic"] = "strict",
      ["_routing"] = new JsonObject { ["required"] = true },
      ["_source"] = new JsonObject { ["excludes"] = new JsonArray(OpenSearchFields.BundleTextField) },
      ["properties"] = properties,
    };
  }

  /// <summary>The body that creates the index: shards, replicas, refresh interval, the file name, page text and barcode analyzers, the sort normalizer and the mappings.</summary>
  /// <param name="shards">Primary shards (fixed at creation).</param>
  /// <param name="replicas">Replicas of each primary.</param>
  /// <param name="refreshInterval">How often new writes become searchable, e.g. <c>1s</c>.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="shards"/> is below 1 or <paramref name="replicas"/> is negative.</exception>
  /// <exception cref="ArgumentException"><paramref name="refreshInterval"/> is blank.</exception>
  public static JsonObject BuildCreateIndexBody(int shards = 1, int replicas = 0, string refreshInterval = "1s")
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(shards, 1);
    ArgumentOutOfRangeException.ThrowIfNegative(replicas);
    ArgumentException.ThrowIfNullOrWhiteSpace(refreshInterval);

    return new JsonObject
    {
      ["settings"] = new JsonObject
      {
        ["index"] = new JsonObject
        {
          ["number_of_shards"] = shards.ToString(CultureInfo.InvariantCulture),
          ["number_of_replicas"] = replicas.ToString(CultureInfo.InvariantCulture),
          ["refresh_interval"] = refreshInterval,
          ["max_result_window"] = MaxResultWindow.ToString(CultureInfo.InvariantCulture),
          ["max_inner_result_window"] = MaxInnerResultWindow.ToString(CultureInfo.InvariantCulture),
        },
        ["analysis"] = new JsonObject
        {
          ["tokenizer"] = new JsonObject
          {
            [FileNameTokenizer] = new JsonObject { ["type"] = "pattern", ["pattern"] = FileNamePattern },
          },
          ["analyzer"] = new JsonObject
          {
            [FileNameAnalyzer] = new JsonObject
            {
              ["type"] = "custom",
              ["tokenizer"] = FileNameTokenizer,
              ["filter"] = new JsonArray("lowercase", "asciifolding"),
            },
            [FileNameSearchAnalyzer] = new JsonObject
            {
              ["type"] = "custom",
              ["tokenizer"] = FileNameTokenizer,
              ["filter"] = new JsonArray("lowercase", "asciifolding", EnglishStopFilter),
            },
            [PageTextAnalyzer] = new JsonObject
            {
              ["type"] = "custom",
              ["tokenizer"] = "standard",
              ["filter"] = new JsonArray(EnglishPossessiveStemmerFilter, "lowercase", PageTextFoldingFilter, EnglishStopFilter, EnglishStemmerFilter),
            },
            [BarcodeAnalyzer] = new JsonObject
            {
              ["type"] = "custom",
              ["tokenizer"] = "keyword",
              ["filter"] = new JsonArray("lowercase"),
            },
            [BarcodeSearchAnalyzer] = new JsonObject
            {
              ["type"] = "custom",
              ["tokenizer"] = "keyword",
              ["filter"] = new JsonArray("lowercase", EnglishStopFilter),
            },
            [StandardSearchAnalyzer] = new JsonObject
            {
              ["type"] = "standard",
              ["stopwords"] = "_english_",
            },
          },
          ["normalizer"] = new JsonObject
          {
            [SortNormalizer] = new JsonObject
            {
              ["type"] = "custom",
              ["filter"] = new JsonArray("lowercase", "asciifolding"),
            },
          },
          ["filter"] = new JsonObject
          {
            [EnglishStopFilter] = new JsonObject { ["type"] = "stop", ["stopwords"] = "_english_" },
            [EnglishStemmerFilter] = new JsonObject { ["type"] = "stemmer", ["language"] = "english" },
            [EnglishPossessiveStemmerFilter] = new JsonObject { ["type"] = "stemmer", ["language"] = "possessive_english" },
            [PageTextFoldingFilter] = new JsonObject { ["type"] = "asciifolding", ["preserve_original"] = true },
          },
        },
      },
      ["mappings"] = BuildMappings(),
    };
  }

  private static OpenSearchFieldMapping Keyword(string name) => new(name, "keyword");

  // Words split by the standard tokenizer; query text also loses English stop words (see the remarks).
  private static OpenSearchFieldMapping StandardText(string name) => new(name, "text", "standard", StandardSearchAnalyzer);
}