using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// The arguments of the <c>seed</c> command (TEST-5): which part of the sample set to load and how. With
/// <see cref="OutputFolder"/> the set is written to a folder instead of uploaded (export mode).
/// </summary>
public sealed partial record SeedOptions
{
  /// <summary>The default API address (the API's <c>http</c> launch profile).</summary>
  public static readonly Uri DefaultApi = new("http://localhost:5233/");

  /// <summary>The default token endpoint (the dev stack's Keycloak <c>scrinium</c> realm).</summary>
  public static readonly Uri DefaultTokenUrl = new("http://localhost:8180/realms/scrinium/protocol/openid-connect/token");

  /// <summary>The default number of documents.</summary>
  public const int DefaultCount = 1000;

  /// <summary>The default most jobs still processing at once.</summary>
  public const int DefaultMaxInFlight = 200;

  /// <summary>The default number of uploads sent at once.</summary>
  public const int DefaultUploads = 4;

  /// <summary>The highest <see cref="Uploads"/>.</summary>
  public const int MaxUploads = 64;

  /// <summary>The default number of days upload dates are spread over: 26 full weeks and a little more.</summary>
  public const int DefaultSpreadDays = 190;

  /// <summary>The highest <see cref="SpreadDays"/>.</summary>
  public const int MaxSpreadDays = 730;

  /// <summary>The default time without any progress after which the run stops.</summary>
  public static readonly TimeSpan DefaultStallTimeout = TimeSpan.FromMinutes(10);

  /// <summary>The usage text printed for bad arguments.</summary>
  public const string Usage =
    """
    Usage: Scrinium.DocumentGenerator seed [options]
      --count <n>             Documents 1 to n of the sample set (default 1000). A larger count than an earlier run extends it.
      --seed <n>              The set's seed (default 1). The same seed always gives the same set.
      --scan-share <0..1>     Share of background documents made as scans, for an OCR load test (default 0).
      --fast                  Make every background document a one-page text PDF, the quickest to process (no conversion,
                              no OCR), for a large demo set. Not with --scan-share.
      --force                 Start again: ignore the progress file (or, with --output, replace the folder's export).
      --output <folder>       Write the files, manifest.csv and expected-searches.json to the folder; upload nothing.
    Upload only (not with --output):
      --api <url>             The API (default http://localhost:5233/).
      --max-in-flight <n>     Most jobs still processing before uploading pauses (default 200).
      --uploads <n>           Uploads sent at once, 1 to 64 (default 4).
      --stall-timeout <time>  Stop when nothing progresses this long, e.g. 90s, 10m, 1h (default 10m).
      --spread-days <n>       Spread the upload dates over the last n days, 0 to 730 (default 190); 0 keeps the real dates.
                              Needs the local dev database in SCRINIUM_SEED_DATABASE.
      --token-url <url>       Keycloak's token endpoint, for refreshing tokens (default: the dev realm).
    Tokens come from SCRINIUM_SEED_USER_TOKEN and SCRINIUM_SEED_ADMIN_TOKEN (and optionally
    SCRINIUM_SEED_USER_REFRESH_TOKEN and SCRINIUM_SEED_ADMIN_REFRESH_TOKEN), never from arguments.
    """;

  private static readonly string[] UploadOnlyOptions = ["--api", "--max-in-flight", "--uploads", "--stall-timeout", "--spread-days", "--token-url"];

  /// <summary>The API to upload to.</summary>
  public Uri Api { get; init; } = DefaultApi;

  /// <summary>Documents 1 to this number are loaded or written.</summary>
  public int Count { get; init; } = DefaultCount;

  /// <summary>The set's seed.</summary>
  public int Seed { get; init; } = 1;

  /// <summary>The share (0 to 1) of background documents made as scans.</summary>
  public double ScanShare { get; init; }

  /// <summary>The most jobs that may be neither ready nor failed before uploading pauses.</summary>
  public int MaxInFlight { get; init; } = DefaultMaxInFlight;

  /// <summary>How many uploads are sent at once.</summary>
  public int Uploads { get; init; } = DefaultUploads;

  /// <summary>The time without an accepted upload or a finished job after which the run stops.</summary>
  public TimeSpan StallTimeout { get; init; } = DefaultStallTimeout;

  /// <summary>Over how many days, ending today, the upload dates are spread; 0 keeps the real dates.</summary>
  public int SpreadDays { get; init; } = DefaultSpreadDays;

  /// <summary>
  /// Whether every background document is a one-page PDF with a text layer, the quickest to process (see
  /// <see cref="SampleCorpus.Enumerate"/>).
  /// </summary>
  public bool Fast { get; init; }

  /// <summary>Whether to start again, ignoring (and replacing) earlier progress or an earlier export.</summary>
  public bool Force { get; init; }

  /// <summary>The folder to export to, or <c>null</c> to upload.</summary>
  public string? OutputFolder { get; init; }

  /// <summary>Keycloak's token endpoint, for refreshing the dev tokens.</summary>
  public Uri TokenUrl { get; init; } = DefaultTokenUrl;

  /// <summary>Whether the set is written to <see cref="OutputFolder"/> instead of uploaded.</summary>
  [MemberNotNullWhen(true, nameof(OutputFolder))]
  public bool IsExport => OutputFolder is not null;

  /// <summary>Parses the arguments after <c>seed</c>.</summary>
  /// <param name="args">The arguments.</param>
  /// <param name="options">The options, when the arguments are valid.</param>
  /// <param name="error">What is wrong, when they are not.</param>
  /// <returns>Whether the arguments are valid.</returns>
  public static bool TryParse(IReadOnlyList<string> args, [NotNullWhen(true)] out SeedOptions? options, [NotNullWhen(false)] out string? error)
  {
    ArgumentNullException.ThrowIfNull(args);
    options = null;
    SeedOptions parsed = new();
    HashSet<string> given = new(StringComparer.Ordinal);
    for (int i = 0; i < args.Count; i++)
    {
      string name = args[i];
      if (!given.Add(name))
      {
        error = name + " is given twice.";
        return false;
      }

      if (name == "--force")
      {
        parsed = parsed with { Force = true };
        continue;
      }

      if (name == "--fast")
      {
        parsed = parsed with { Fast = true };
        continue;
      }

      if (i + 1 >= args.Count)
      {
        error = name.StartsWith("--", StringComparison.Ordinal) && IsValueOption(name) ? name + " needs a value." : "Unknown option " + name + ".";
        return false;
      }

      string value = args[++i];
      string? problem = Apply(ref parsed, name, value);
      if (problem is not null)
      {
        error = problem;
        return false;
      }
    }

    if (parsed.Fast && parsed.ScanShare > 0)
    {
      error = "--fast makes no scans and can't be used with --scan-share.";
      return false;
    }

    if (parsed.IsExport)
    {
      string? conflict = UploadOnlyOptions.FirstOrDefault(given.Contains);
      if (conflict is not null)
      {
        error = conflict + " is for uploading and can't be used with --output.";
        return false;
      }
    }

    options = parsed;
    error = null;
    return true;
  }

  /// <summary>Parses a duration such as <c>90s</c>, <c>10m</c>, <c>1h</c> or <c>00:10:00</c>.</summary>
  /// <returns>The duration, or <c>null</c> when the text is not a positive duration.</returns>
  public static TimeSpan? ParseDuration(string text)
  {
    ArgumentNullException.ThrowIfNull(text);
    Match match = DurationPattern().Match(text);
    TimeSpan? duration = null;
    if (match.Success && long.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long amount) && amount <= int.MaxValue)
    {
      duration = match.Groups[2].Value switch
      {
        "ms" => TimeSpan.FromMilliseconds(amount),
        "s" => TimeSpan.FromSeconds(amount),
        "m" => TimeSpan.FromMinutes(amount),
        _ => TimeSpan.FromHours(amount),
      };
    }
    else if (TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out TimeSpan parsed))
    {
      duration = parsed;
    }

    return duration > TimeSpan.Zero ? duration : null;
  }

  private static bool IsValueOption(string name) =>
    name is "--api" or "--count" or "--seed" or "--scan-share" or "--max-in-flight" or "--uploads" or "--stall-timeout" or "--spread-days" or "--output" or "--token-url";

  private static string? Apply(ref SeedOptions options, string name, string value)
  {
    switch (name)
    {
      case "--count" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int count) && count >= 1:
        options = options with { Count = count };
        return null;
      case "--count":
        return "--count must be a whole number of at least 1.";
      case "--seed" when int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int seed):
        options = options with { Seed = seed };
        return null;
      case "--seed":
        return "--seed must be a whole number.";
      case "--scan-share" when double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double share) && share is >= 0 and <= 1:
        options = options with { ScanShare = share };
        return null;
      case "--scan-share":
        return "--scan-share must be a number from 0 to 1.";
      case "--max-in-flight" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int max) && max >= 1:
        options = options with { MaxInFlight = max };
        return null;
      case "--max-in-flight":
        return "--max-in-flight must be a whole number of at least 1.";
      case "--uploads" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int uploads) && uploads is >= 1 and <= MaxUploads:
        options = options with { Uploads = uploads };
        return null;
      case "--uploads":
        return "--uploads must be a whole number from 1 to 64.";
      case "--stall-timeout" when ParseDuration(value) is { } timeout:
        options = options with { StallTimeout = timeout };
        return null;
      case "--stall-timeout":
        return "--stall-timeout must be a positive duration such as 90s, 10m or 1h.";
      case "--spread-days" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int days) && days <= MaxSpreadDays:
        options = options with { SpreadDays = days };
        return null;
      case "--spread-days":
        return "--spread-days must be a whole number from 0 to 730.";
      case "--api" when HttpUri(value) is { } api:
        options = options with { Api = api.AbsoluteUri.EndsWith('/') ? api : new Uri(api.AbsoluteUri + "/") };
        return null;
      case "--api":
        return "--api must be an http or https address.";
      case "--token-url" when HttpUri(value) is { } tokenUrl:
        options = options with { TokenUrl = tokenUrl };
        return null;
      case "--token-url":
        return "--token-url must be an http or https address.";
      case "--output" when !string.IsNullOrWhiteSpace(value):
        options = options with { OutputFolder = value };
        return null;
      case "--output":
        return "--output needs a folder.";
      default:
        return "Unknown option " + name + ".";
    }
  }

  /// <summary>Parses an absolute http or https address; <c>null</c> when it isn't one.</summary>
  internal static Uri? HttpUri(string value) =>
    Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) ? uri : null;

  [GeneratedRegex("^([0-9]+)(ms|s|m|h)$", RegexOptions.CultureInvariant)]
  private static partial Regex DurationPattern();
}