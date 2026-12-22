using System.Globalization;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Queries;
using Scrinium.SearchBenchmark.Running;

namespace Scrinium.SearchBenchmark;

/// <summary>The tool's options, read from the command line.</summary>
/// <param name="Phase">What to do.</param>
/// <param name="SolrUrl">Solr's root, ending in <c>/solr/</c>.</param>
/// <param name="Core">The benchmark core.</param>
/// <param name="ReportPath">Where the report goes.</param>
/// <param name="Shape">The data shape.</param>
/// <param name="Settings">How much the run measures.</param>
/// <param name="LoadParallelism">Parallel requests while generating.</param>
/// <param name="BatchSheets">Sheets per request while generating.</param>
public sealed record BenchmarkOptions(
  BenchmarkPhase Phase,
  Uri SolrUrl,
  string Core,
  string ReportPath,
  DataShape Shape,
  RunSettings Settings,
  int LoadParallelism,
  int BatchSheets)
{
  /// <summary>The Solr root when <c>--solr-url</c> isn't given (the script's container).</summary>
  public static readonly Uri DefaultSolrUrl = new("http://localhost:8984/solr/");

  /// <summary>The core when <c>--core</c> isn't given.</summary>
  public const string DefaultCore = "scrinium-bench";

  /// <summary>The OpenSearch node when <c>--opensearch-url</c> isn't given (the script's container).</summary>
  public static readonly Uri DefaultOpenSearchUrl = new("http://localhost:9201/");

  /// <summary>The engine to load and query (<c>--engine</c>); Solr unless given.</summary>
  public BenchEngineKind Engine { get; init; } = BenchEngineKind.Solr;

  /// <summary>The OpenSearch node's address, ending in <c>/</c> (<c>--opensearch-url</c>); the index is <see cref="Core"/>.</summary>
  public Uri OpenSearchUrl { get; init; } = DefaultOpenSearchUrl;

  /// <summary>The report's title (<c>--title</c>), or <c>null</c> for the engine's default.</summary>
  public string? Title { get; init; }

  /// <summary>The usage text printed for bad arguments.</summary>
  public const string Usage =
    "Usage: Scrinium.SearchBenchmark --phase generate|run|all [--engine solr|opensearch] [--solr-url <url>] [--opensearch-url <url>]\n"
    + "         [--core <core or index name>] [--report <path>] [--title <text>]\n"
    + "  data:  [--sheets N] [--seed N] [--mean-bundle-size X] [--max-bundle-size N] [--containers N] [--users N]\n"
    + "         [--departments N] [--roles N] [--wide-roles N] [--override-share X] [--words-per-page N] [--vocabulary N]\n"
    + "  run:   [--requests N] [--repeats N] [--warmup N] [--load-seconds N] [--load-clients N] [--variants ABCDEF]\n"
    + "  load:  [--parallelism N] [--batch-sheets N]\n"
    + "OpenSearch runs variant C only (the default there). docker/search-benchmark.ps1 starts the engine's container and passes these.";

  /// <summary>Reads the options.</summary>
  /// <param name="args">The command-line arguments.</param>
  /// <param name="defaultReportPath">Where the report goes when <c>--report</c> isn't given.</param>
  /// <exception cref="ArgumentException">An unknown, incomplete or invalid argument; the message says which.</exception>
  public static BenchmarkOptions Parse(IReadOnlyList<string> args, string defaultReportPath)
  {
    ArgumentNullException.ThrowIfNull(args);
    ArgumentException.ThrowIfNullOrWhiteSpace(defaultReportPath);

    BenchmarkPhase? phase = null;
    Uri solrUrl = DefaultSolrUrl;
    string core = DefaultCore;
    string report = defaultReportPath;
    DataShape shape = new();
    RunSettings settings = new();
    int parallelism = 8;
    int batchSheets = 5000;
    BenchEngineKind engine = BenchEngineKind.Solr;
    Uri openSearchUrl = DefaultOpenSearchUrl;
    string? title = null;
    bool variantsGiven = false;

    for (int i = 0; i < args.Count; i++)
    {
      string name = args[i];
      if (!name.StartsWith("--", StringComparison.Ordinal))
      {
        throw new ArgumentException($"Unknown argument '{name}'.");
      }

      if (i + 1 >= args.Count || string.IsNullOrWhiteSpace(args[i + 1]))
      {
        throw new ArgumentException($"{name} needs a value.");
      }

      string value = args[++i];
      switch (name)
      {
        case "--phase":
          phase = value.ToLowerInvariant() switch
          {
            "generate" => BenchmarkPhase.Generate,
            "run" => BenchmarkPhase.Run,
            "all" => BenchmarkPhase.All,
            _ => throw new ArgumentException($"--phase must be generate, run or all, not '{value}'."),
          };
          break;
        case "--solr-url":
          solrUrl = ParseUrl(name, value);
          break;
        case "--opensearch-url":
          openSearchUrl = ParseUrl(name, value);
          break;
        case "--engine":
          engine = value.ToLowerInvariant() switch
          {
            "solr" => BenchEngineKind.Solr,
            "opensearch" => BenchEngineKind.OpenSearch,
            _ => throw new ArgumentException($"--engine must be solr or opensearch, not '{value}'."),
          };
          break;
        case "--title":
          title = value;
          break;
        case "--core":
          core = value;
          break;
        case "--report":
          report = value;
          break;
        case "--sheets":
          shape = shape with { Sheets = Int(name, value) };
          break;
        case "--seed":
          shape = shape with { Seed = Int(name, value) };
          break;
        case "--mean-bundle-size":
          shape = shape with { MeanBundleSize = Double(name, value) };
          break;
        case "--max-bundle-size":
          shape = shape with { MaxBundleSize = Int(name, value) };
          break;
        case "--containers":
          shape = shape with { Containers = Int(name, value) };
          break;
        case "--users":
          shape = shape with { Users = Int(name, value) };
          break;
        case "--departments":
          shape = shape with { Departments = Int(name, value) };
          break;
        case "--roles":
          shape = shape with { Roles = Int(name, value) };
          break;
        case "--wide-roles":
          shape = shape with { WideRoles = Int(name, value) };
          break;
        case "--override-share":
          shape = shape with { OverrideShare = Double(name, value) };
          break;
        case "--words-per-page":
          shape = shape with { WordsPerPage = Int(name, value) };
          break;
        case "--vocabulary":
          shape = shape with { VocabularySize = Int(name, value) };
          break;
        case "--requests":
          settings = settings with { Requests = Positive(name, value) };
          break;
        case "--repeats":
          settings = settings with { SameUserRepeats = Positive(name, value) };
          break;
        case "--warmup":
          settings = settings with { Warmup = Int(name, value) };
          break;
        case "--load-seconds":
          settings = settings with { LoadSeconds = Int(name, value) };
          break;
        case "--load-clients":
          settings = settings with { LoadClients = Positive(name, value) };
          break;
        case "--variants":
          settings = settings with { Variants = ParseVariants(value) };
          variantsGiven = true;
          break;
        case "--parallelism":
          parallelism = Positive(name, value);
          settings = settings with { Parallelism = parallelism };
          break;
        case "--batch-sheets":
          batchSheets = Positive(name, value);
          settings = settings with { BatchSize = batchSheets };
          break;
        default:
          throw new ArgumentException($"Unknown argument '{name}'.");
      }
    }

    if (phase is not BenchmarkPhase chosen)
    {
      throw new ArgumentException("--phase is required.");
    }

    if (settings.Warmup < 0 || settings.LoadSeconds < 0)
    {
      throw new ArgumentException("--warmup and --load-seconds must not be negative.");
    }

    if (engine == BenchEngineKind.OpenSearch)
    {
      if (!variantsGiven)
      {
        settings = settings with { Variants = [AclVariant.SheetTokens] };
      }
      else if (settings.Variants.Any(v => v != AclVariant.SheetTokens))
      {
        throw new ArgumentException("--engine opensearch runs variant C only.");
      }
    }

    shape.Validate();
    return new BenchmarkOptions(chosen, solrUrl, core, report, shape, settings, parallelism, batchSheets)
    {
      Engine = engine,
      OpenSearchUrl = openSearchUrl,
      Title = title,
    };
  }

  private static List<AclVariant> ParseVariants(string value)
  {
    List<AclVariant> variants = [];
    foreach (char letter in value.ToUpperInvariant())
    {
      AclVariant variant = AclVariants.All.FirstOrDefault(v => v.Letter()[0] == letter, (AclVariant)(-1));
      if ((int)variant < 0)
      {
        throw new ArgumentException($"--variants takes the letters A to F, not '{value}'.");
      }

      if (!variants.Contains(variant))
      {
        variants.Add(variant);
      }
    }

    return variants;
  }

  private static int Int(string name, string value) =>
    int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)
      ? number
      : throw new ArgumentException($"{name} needs a whole number, not '{value}'.");

  private static int Positive(string name, string value)
  {
    int number = Int(name, value);
    return number >= 1 ? number : throw new ArgumentException($"{name} must be at least 1.");
  }

  private static double Double(string name, string value) =>
    double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
      ? number
      : throw new ArgumentException($"{name} needs a number, not '{value}'.");

  private static Uri ParseUrl(string name, string value)
  {
    if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? url) || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
    {
      throw new ArgumentException($"{name} '{value}' is not an http(s) address.");
    }

    return url.AbsoluteUri.EndsWith('/') ? url : new Uri(url.AbsoluteUri + "/");
  }
}