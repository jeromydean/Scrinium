using System.Globalization;
using System.Text.Json.Nodes;
using Scrinium.Infrastructure.Search.Solr;

namespace Scrinium.Infrastructure.Search.OpenSearch;

/// <summary>
/// The OpenSearch index's settings and mapping (SEARCH-12 spike). The documents are the Solr ones
/// (<see cref="SolrSheetDocument"/>, <see cref="SolrBundleDocument"/>), so the fields are
/// <see cref="SolrSchema.RequiredFields"/> plus <c>id</c>, each Solr type translated to its OpenSearch
/// counterpart. The mapping is <c>"dynamic": "strict"</c> (an unknown field is an error, not a guess) and
/// requires routing on every write, so a bundle's documents always share a shard.
/// </summary>
/// <remarks>
/// The <c>standard</c> and file name fields drop English stop words from query text (but not when
/// indexing). <c>simple_query_string</c> requires every word in at least one field, and <c>english</c>
/// removes "the" from <c>page_text</c>; without the same in the other fields "the invoice" would demand
/// "the" in a file name or title and miss a page that reads "the invoice". The cost: a stop word alone
/// can't find a file name.
/// </remarks>
public static class OpenSearchMapping
{
  /// <summary>The analyzer for file names, equal to Solr's <see cref="SolrSchema.FileNameType"/>.</summary>
  public const string FileNameAnalyzer = SolrSchema.FileNameTypeName;

  /// <summary>The pattern <see cref="FileNameAnalyzer"/> splits at, the one in <see cref="SolrSchema.FileNameType"/>.</summary>
  public const string FileNamePattern = """[\s._\-()\[\]]+""";

  /// <summary>
  /// The deepest page a search may reach (<c>from + size</c>): the API's largest offset (10,000) plus its
  /// largest limit (100). OpenSearch's default <c>index.max_result_window</c> is 10,000.
  /// </summary>
  public const int MaxResultWindow = 10_100;

  /// <summary>The query-time analyzer of the <c>standard</c> fields: <c>standard</c> with English stop words.</summary>
  public const string StandardSearchAnalyzer = "standard_search";

  /// <summary>The query-time analyzer of file names: <see cref="FileNameAnalyzer"/> plus English stop words.</summary>
  public const string FileNameSearchAnalyzer = "text_filename_search";

  private const string FileNameTokenizer = "filename_tokenizer";

  /// <summary>
  /// The mapping of each field: its OpenSearch type and, for text, its analyzer. Keyed by field name, in
  /// <see cref="SolrSchema.RequiredFields"/> order after <c>id</c>.
  /// </summary>
  public static IReadOnlyList<OpenSearchFieldMapping> Fields { get; } =
  [
    new(SolrQuery.IdField, "keyword"),
    .. SolrSchema.RequiredFields.Select(f => Translate(f.Name, f.Type)),
  ];

  /// <summary>
  /// Translates one Solr field type to OpenSearch: <c>string</c> → <c>keyword</c>, <c>plong</c> →
  /// <c>long</c>, <c>pint</c> → <c>integer</c>, <c>pdate</c> → <c>date</c>, <c>text_en</c> → <c>text</c>
  /// with the <c>english</c> analyzer, <c>text_general</c> → <c>text</c> with <c>standard</c> (searched
  /// with <see cref="StandardSearchAnalyzer"/>), <c>text_filename</c> → <c>text</c> with
  /// <see cref="FileNameAnalyzer"/> (searched with <see cref="FileNameSearchAnalyzer"/>).
  /// </summary>
  /// <exception cref="ArgumentException"><paramref name="solrType"/> has no translation.</exception>
  public static OpenSearchFieldMapping Translate(string name, string solrType)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    ArgumentNullException.ThrowIfNull(solrType);

    return solrType switch
    {
      "string" => new(name, "keyword"),
      "plong" => new(name, "long"),
      "pint" => new(name, "integer"),
      "pdate" => new(name, "date"),
      "text_en" => new(name, "text", "english"),
      "text_general" => new(name, "text", "standard", StandardSearchAnalyzer),
      SolrSchema.FileNameTypeName => new(name, "text", FileNameAnalyzer, FileNameSearchAnalyzer),
      _ => throw new ArgumentException("Solr type '" + solrType + "' of field '" + name + "' has no OpenSearch mapping.", nameof(solrType)),
    };
  }

  /// <summary>The <c>mappings</c> object: strict, routing required, every field of <see cref="Fields"/>.</summary>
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
      ["properties"] = properties,
    };
  }

  /// <summary>The body that creates the index: shards, replicas, refresh interval, the file name analyzer and the mappings.</summary>
  /// <param name="shards">Primary shards (fixed at creation).</param>
  /// <param name="replicas">Replicas of each primary.</param>
  /// <param name="refreshInterval">How often new writes become searchable, e.g. <c>1s</c> (like Solr's <c>commitWithin=1000</c>).</param>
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
              ["filter"] = new JsonArray("lowercase", "asciifolding", "english_stop"),
            },
            [StandardSearchAnalyzer] = new JsonObject
            {
              ["type"] = "standard",
              ["stopwords"] = "_english_",
            },
          },
          ["filter"] = new JsonObject
          {
            ["english_stop"] = new JsonObject { ["type"] = "stop", ["stopwords"] = "_english_" },
          },
        },
      },
      ["mappings"] = BuildMappings(),
    };
  }
}