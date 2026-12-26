using System.Globalization;
using Scrinium.SearchBenchmark.Data;
using Scrinium.SearchBenchmark.Queries;
using Scrinium.SearchBenchmark.Running;

namespace Scrinium.SearchBenchmark;

/// <summary>The tool's options, read from the command line.</summary>
/// <param name="Phase">What to do.</param>
/// <param name="OpenSearchUrl">The OpenSearch node's address, ending in <c>/</c>.</param>
/// <param name="Index">The benchmark index.</param>
/// <param name="ReportPath">Where the report goes.</param>
/// <param name="Shape">The data shape.</param>
/// <param name="Settings">How much the run measures.</param>
/// <param name="LoadParallelism">Parallel requests while generating.</param>
/// <param name="BatchSheets">Sheets per request while generating.</param>
public sealed record BenchmarkOptions(
  BenchmarkPhase Phase,
  Uri OpenSearchUrl,
  string Index,
  string ReportPath,
  DataShape Shape,
  RunSettings Settings,
  int LoadParallelism,
  int BatchSheets)
{
  /// <summary>The index when <c>--index</c> isn't given.</summary>
  public const string DefaultIndex = "scrinium-bench";

  /// <summary>The OpenSearch node when <c>--opensearch-url</c> isn't given (the script's container).</summary>
  public static readonly Uri DefaultOpenSearchUrl = new("http://localhost:9201/");

  /// <summary>The report's title (<c>--title</c>), or <c>null</c> for the engine's default.</summary>
  public string? Title { get; init; }

  /// <summary>What to compare (<c>--suite</c>).</summary>
  public BenchmarkSuite Suite { get; init; } = BenchmarkSuite.Acl;

  /// <summary>The share of bundles with a planted word pair in the bundles suite when <c>--planted-share</c> isn't given.</summary>
  public const double DefaultPlantedShare = 0.2;

  /// <summary>The usage text printed for bad arguments.</summary>
  public const string Usage =
    "Usage: Scrinium.SearchBenchmark --phase generate|run|all [--opensearch-url <url>]\n"
    + "         [--index <index name>] [--report <path>] [--title <text>] [--suite acl|bundles]\n"
    + "  data:  [--sheets N] [--seed N] [--mean-bundle-size X] [--max-bundle-size N] [--containers N] [--users N]\n"
    + "         [--departments N] [--roles N] [--wide-roles N] [--override-share X] [--words-per-page N] [--vocabulary N]\n"
    + "         [--document-types N] [--tags N] [--uploaders N]\n"
    + "         [--long-bundle-share X] [--planted-share X]\n"
    + "  run:   [--requests N] [--repeats N] [--warmup N] [--load-seconds N] [--load-clients N] [--variants C]\n"
    + "  load:  [--parallelism N] [--batch-sheets N]\n"
    + "Only variant C (tokens on every sheet, what production does) runs. docker/search-benchmark.ps1 starts the container and passes these.";

  /// <summary>Reads the options.</summary>
  /// <param name="args">The command-line arguments.</param>
  /// <param name="defaultReportPath">Where the report goes when <c>--report</c> isn't given.</param>
  /// <exception cref="ArgumentException">An unknown, incomplete or invalid argument; the message says which.</exception>
  public static BenchmarkOptions Parse(IReadOnlyList<string> args, string defaultReportPath)
  {
    ArgumentNullException.ThrowIfNull(args);
    ArgumentException.ThrowIfNullOrWhiteSpace(defaultReportPath);

    BenchmarkPhase? phase = null;
    string index = DefaultIndex;
    string report = defaultReportPath;
    DataShape shape = new();
    RunSettings settings = new();
    int parallelism = 8;
    int batchSheets = 5000;
    Uri openSearchUrl = DefaultOpenSearchUrl;
    string? title = null;
    bool variantsGiven = false;
    BenchmarkSuite suite = BenchmarkSuite.Acl;
    double? plantedShare = null;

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
        case "--opensearch-url":
          openSearchUrl = ParseUrl(name, value);
          break;
        case "--suite":
          suite = value.ToLowerInvariant() switch
          {
            "acl" => BenchmarkSuite.Acl,
            "bundles" => BenchmarkSuite.Bundles,
            _ => throw new ArgumentException($"--suite must be acl or bundles, not '{value}'."),
          };
          break;
        case "--long-bundle-share":
          shape = shape with { LongBundleShare = Double(name, value) };
          break;
        case "--planted-share":
          plantedShare = Double(name, value);
          break;
        case "--title":
          title = value;
          break;
        case "--index":
          index = value;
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
        case "--document-types":
          shape = shape with { DocumentTypes = Int(name, value) };
          break;
        case "--tags":
          shape = shape with { Tags = Int(name, value) };
          break;
        case "--uploaders":
          shape = shape with { Uploaders = Int(name, value) };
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

    // The other variants needed Solr's join (SEARCH-7); OpenSearch has none (SEARCH-14).
    if (!variantsGiven)
    {
      settings = settings with { Variants = [AclVariant.SheetTokens] };
    }
    else if (settings.Variants.Any(v => v != AclVariant.SheetTokens))
    {
      throw new ArgumentException("--variants: only variant C runs on OpenSearch.");
    }

    shape = shape with { PlantedShare = plantedShare ?? (suite == BenchmarkSuite.Bundles ? DefaultPlantedShare : 0) };
    shape.Validate();
    return new BenchmarkOptions(chosen, openSearchUrl, index, report, shape, settings, parallelism, batchSheets)
    {
      Title = title,
      Suite = suite,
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