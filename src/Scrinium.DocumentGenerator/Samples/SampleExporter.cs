using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Scrinium.Core.Ingestion;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// Writes the sample set to a folder instead of uploading it (TEST-5 export mode), to feed the same documents into
/// another system. The folder gets the files (at most <see cref="FilesPerFolder"/> per subfolder), <c>manifest.csv</c>,
/// <c>expected-searches.json</c>, <c>README.txt</c> and <c>export.json</c>. A second run with the same seed and scan
/// share skips every file that is already there with the size and SHA-256 its manifest row records.
/// </summary>
public sealed class SampleExporter
{
  /// <summary>The most files in one subfolder of <see cref="FilesFolder"/>.</summary>
  public const int FilesPerFolder = 1000;

  /// <summary>The folder the documents go to.</summary>
  public const string FilesFolder = "files";

  /// <summary>The manifest's file name.</summary>
  public const string ManifestFile = "manifest.csv";

  /// <summary>The planted search targets' file name.</summary>
  public const string ExpectedSearchesFile = "expected-searches.json";

  /// <summary>The readme's file name.</summary>
  public const string ReadmeFile = "README.txt";

  /// <summary>The file that says which set the folder holds.</summary>
  public const string ExportInfoFile = "export.json";

  private const int ReportEvery = 1000;

  private static readonly string[] OwnEntries = [FilesFolder, ManifestFile, ExpectedSearchesFile, ReadmeFile, ExportInfoFile];

  private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

  private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

  private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

  private readonly ISampleFileSink _sink;
  private readonly TimeProvider _time;
  private readonly TextWriter _output;

  /// <summary>Creates the exporter.</summary>
  /// <param name="sink">The folder to write to.</param>
  /// <param name="time">The clock for the rate and the readme's generation time.</param>
  /// <param name="output">Where progress lines and the summary go.</param>
  public SampleExporter(ISampleFileSink sink, TimeProvider time, TextWriter output)
  {
    ArgumentNullException.ThrowIfNull(sink);
    ArgumentNullException.ThrowIfNull(time);
    ArgumentNullException.ThrowIfNull(output);
    _sink = sink;
    _time = time;
    _output = output;
  }

  /// <summary>The generator's version, as the readme and <c>export.json</c> record it.</summary>
  public static string GeneratorVersion =>
    typeof(SampleExporter).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
    ?? typeof(SampleExporter).Assembly.GetName().Version?.ToString() ?? "unknown";

  /// <summary>The subfolder of <see cref="FilesFolder"/> that holds document <paramref name="number"/>, e.g. <c>001001-002000</c>.</summary>
  public static string FolderFor(int number)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
    int first = ((number - 1) / FilesPerFolder * FilesPerFolder) + 1;
    return first.ToString("D6", Invariant) + "-" + (first + FilesPerFolder - 1).ToString("D6", Invariant);
  }

  /// <summary>Where <paramref name="document"/> is written in the export folder.</summary>
  public static string PathFor(SampleDocument document)
  {
    ArgumentNullException.ThrowIfNull(document);
    return FilesFolder + "/" + FolderFor(document.Number) + "/" + document.Number.ToString("D6", Invariant) + "-" + document.FileName;
  }

  /// <summary>Writes documents 1 to <see cref="SeedOptions.Count"/>.</summary>
  /// <param name="options">The options; <see cref="SeedOptions.IsExport"/> must be set.</param>
  /// <param name="commandLine">The command line, for the readme.</param>
  /// <param name="cancellationToken">Stops the export; what was written stays and a later run resumes.</param>
  /// <returns>0 when written; 1 when the folder was refused or a file couldn't be written.</returns>
  public async Task<int> ExportAsync(SeedOptions options, string commandLine, CancellationToken cancellationToken)
  {
    ArgumentNullException.ThrowIfNull(options);
    ArgumentNullException.ThrowIfNull(commandLine);
    if (!options.IsExport)
    {
      throw new ArgumentException("The options have no output folder.", nameof(options));
    }

    string current = ExportInfoFile;
    try
    {
      if (!await PrepareFolderAsync(options, cancellationToken))
      {
        return 1;
      }

      await _sink.WriteAsync(ExportInfoFile, Serialize(new ExportInfo(options.Seed, options.ScanShare, GeneratorVersion, options.Fast)), cancellationToken);

      current = ManifestFile;
      Dictionary<int, ManifestRow> rows = await ReadManifestAsync(cancellationToken);
      bool manifestStarted = _sink.Length(ManifestFile) is > 0;
      DateTimeOffset started = _time.GetUtcNow();
      int written = 0;
      int skipped = 0;
      long writtenBytes = 0;
      long writtenPages = 0;
      foreach (SampleDocument document in SampleCorpus.Enumerate(options.Seed, options.Count, options.ScanShare, options.Fast))
      {
        string path = PathFor(document);
        current = path;
        if (rows.TryGetValue(document.Number, out ManifestRow? existing) && await IsInPlaceAsync(existing, path, cancellationToken))
        {
          skipped++;
        }
        else
        {
          byte[] bytes = SampleWriter.Bytes(document);
          await _sink.WriteAsync(path, bytes, cancellationToken);
          ManifestRow row = RowFor(document, path, bytes);
          rows[document.Number] = row;
          current = ManifestFile;
          await _sink.AppendAsync(ManifestFile, Utf8.GetBytes((manifestStarted ? string.Empty : ManifestCsv.Header) + ManifestCsv.Row(row)), cancellationToken);
          manifestStarted = true;
          written++;
          writtenBytes += bytes.Length;
          writtenPages += document.PageCount;
        }

        if (document.Number % ReportEvery == 0 && document.Number < options.Count)
        {
          double minutes = Math.Max((_time.GetUtcNow() - started).TotalMinutes, 1.0 / 60);
          await _output.WriteLineAsync(
            "written " + document.Number.ToString(Invariant) + "/" + options.Count.ToString(Invariant) + ", " + Size(writtenBytes)
            + ", " + ((long)((written + skipped) / minutes)).ToString(Invariant) + " docs/min");
        }
      }

      List<ManifestRow> ordered = [.. rows.Values.OrderBy(r => r.Number)];
      current = ManifestFile;
      await _sink.WriteAsync(ManifestFile, Utf8.GetBytes(ManifestCsv.Header + string.Concat(ordered.Select(ManifestCsv.Row))), cancellationToken);
      current = ExpectedSearchesFile;
      int highest = ordered.Count > 0 ? ordered[^1].Number : 0;
      await _sink.WriteAsync(ExpectedSearchesFile, Serialize(SampleCore.ExpectedSearches(highest)), cancellationToken);

      TimeSpan elapsed = _time.GetUtcNow() - started;
      long pages = ordered.Sum(r => (long)r.Pages);
      long bytesInAll = ordered.Sum(r => r.Bytes);
      current = ReadmeFile;
      await _sink.WriteAsync(ReadmeFile, Utf8.GetBytes(Readme(options, commandLine, ordered.Count, pages, bytesInAll)), cancellationToken);

      await _output.WriteLineAsync(
        "Written " + written.ToString(Invariant) + " documents, " + writtenPages.ToString(Invariant)
        + " pages, " + Size(writtenBytes) + " in " + Duration(elapsed)
        + (skipped > 0 ? " (" + skipped.ToString(Invariant) + " already there)" : string.Empty));
      return 0;
    }
    catch (IOException exception)
    {
      await _output.WriteLineAsync("Could not write " + current + ": " + exception.Message);
      return 1;
    }
    catch (UnauthorizedAccessException exception)
    {
      await _output.WriteLineAsync("Could not write " + current + ": " + exception.Message);
      return 1;
    }
  }

  // Decides whether the folder may be written to, clearing an earlier export when --force asks for it.
  private async Task<bool> PrepareFolderAsync(SeedOptions options, CancellationToken cancellationToken)
  {
    IReadOnlyList<string> entries = _sink.TopLevelEntries();
    if (entries.Count == 0)
    {
      return true;
    }

    ExportInfo? info = await ReadInfoAsync(cancellationToken);
    bool onlyOwn = entries.All(e => OwnEntries.Contains(e, StringComparer.OrdinalIgnoreCase));
    if (info is null && !(options.Force && onlyOwn && entries.Contains(ManifestFile, StringComparer.OrdinalIgnoreCase)))
    {
      await _output.WriteLineAsync("The folder " + options.OutputFolder + " is not empty and holds no sample export; choose an empty or new folder.");
      return false;
    }

    bool same = info is not null && info.Seed == options.Seed && info.ScanShare == options.ScanShare && info.Fast == options.Fast;
    if (!same && !options.Force)
    {
      await _output.WriteLineAsync(
        "The folder holds an export of seed " + info?.Seed.ToString(Invariant) + " with scan share " + info?.ScanShare.ToString(Invariant)
        + (info?.Fast == true ? " (fast)" : "") + "; pass -Force to replace it.");
      return false;
    }

    if (options.Force)
    {
      // Only the export's own files; anything else the user put in the folder stays.
      foreach (string own in OwnEntries)
      {
        _sink.Delete(own);
      }
    }

    return true;
  }

  private async Task<ExportInfo?> ReadInfoAsync(CancellationToken cancellationToken)
  {
    byte[]? bytes = await _sink.ReadAsync(ExportInfoFile, cancellationToken);
    if (bytes is null)
    {
      return null;
    }

    try
    {
      return JsonSerializer.Deserialize<ExportInfo>(bytes, Json);
    }
    catch (JsonException)
    {
      return null;
    }
  }

  private async Task<Dictionary<int, ManifestRow>> ReadManifestAsync(CancellationToken cancellationToken)
  {
    byte[]? bytes = await _sink.ReadAsync(ManifestFile, cancellationToken);
    Dictionary<int, ManifestRow> rows = [];
    if (bytes is not null)
    {
      // Rows are appended as files are written, so a resumed run may hold a document twice: the last row wins.
      foreach (ManifestRow row in ManifestCsv.Parse(Utf8.GetString(bytes)))
      {
        rows[row.Number] = row;
      }
    }

    return rows;
  }

  private async Task<bool> IsInPlaceAsync(ManifestRow row, string path, CancellationToken cancellationToken)
  {
    if (row.Path != path || _sink.Length(path) != row.Bytes)
    {
      return false;
    }

    byte[]? bytes = await _sink.ReadAsync(path, cancellationToken);
    return bytes is not null && Sha256(bytes) == row.Sha256;
  }

  /// <summary>The manifest row of <paramref name="document"/>, written to <paramref name="path"/> as <paramref name="bytes"/>.</summary>
  public static ManifestRow RowFor(SampleDocument document, string path, byte[] bytes)
  {
    ArgumentNullException.ThrowIfNull(document);
    ArgumentNullException.ThrowIfNull(path);
    ArgumentNullException.ThrowIfNull(bytes);
    return new ManifestRow(
      document.Number,
      path,
      document.FileName,
      SampleFormats.Extension(document.Format),
      document.ContentType,
      bytes.Length,
      Sha256(bytes),
      document.PageCount,
      document.Scanned,
      document.Kind.ToString(),
      document.Industry == SampleIndustry.Medical ? "medical" : "business",
      document.Group,
      document.GroupPosition,
      document.Uploader == SampleUploader.Admin ? "admin" : "user",
      document.Title,
      document.Info?.Author ?? string.Empty,
      document.Info?.Created?.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", Invariant) ?? string.Empty,
      document.PatientId ?? string.Empty,
      document.Barcode is { } barcode ? BarcodeTypes.NameOf(barcode.Type) : string.Empty,
      document.Barcode?.Value ?? string.Empty,
      document.Barcode?.Page.ToString(Invariant) ?? string.Empty);
  }

  private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

  private static byte[] Serialize<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Json);

  private string Readme(SeedOptions options, string commandLine, int documents, long pages, long bytes)
  {
    StringBuilder text = new();
    text.AppendLine("Scrinium sample document set (TEST-5)");
    text.AppendLine("=====================================");
    text.AppendLine();
    text.AppendLine("Every document is synthetic: no real people, organizations or patient records.");
    text.AppendLine("Medical pages say \"" + SampleVocabulary.MedicalBanner + "\"; every page holds the word \"" + SampleVocabulary.Marker + "\".");
    text.AppendLine();
    text.AppendLine("Command line:     " + commandLine);
    text.AppendLine("Seed:             " + options.Seed.ToString(Invariant));
    text.AppendLine("Count:            " + options.Count.ToString(Invariant));
    text.AppendLine("Scan share:       " + options.ScanShare.ToString(Invariant));
    text.AppendLine("Fast:             " + (options.Fast ? "yes (background documents are one-page text PDFs)" : "no"));
    text.AppendLine("Generator:        " + GeneratorVersion);
    text.AppendLine("Bogus:            " + (typeof(Bogus.Faker).Assembly.GetName().Version?.ToString() ?? "unknown"));
    text.AppendLine("Generated:        " + _time.GetUtcNow().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", Invariant));
    text.AppendLine("Documents:        " + documents.ToString(Invariant));
    text.AppendLine("Pages:            " + pages.ToString(Invariant));
    text.AppendLine("Bytes:            " + bytes.ToString(Invariant) + " (" + Size(bytes) + ")");
    text.AppendLine();
    text.AppendLine(FilesFolder + "/                 the documents, " + FilesPerFolder.ToString(Invariant) + " per subfolder, named <number>-<file name>");
    text.AppendLine(ManifestFile + "           one row per document: path, original name, format, size, SHA-256, pages, bundle group, uploader, ...");
    text.AppendLine(ExpectedSearchesFile + " planted search targets and the documents and pages each should find");
    text.AppendLine();
    text.AppendLine("Documents with the same group number belong together (Scrinium uploads them into one bundle; the first creates it).");
    text.AppendLine("See docs/SAMPLE_DATA.md in the Scrinium repository for the targets and how to score search results.");
    return text.ToString();
  }

  private static string Size(long bytes) =>
    bytes >= 1L << 30
      ? (bytes / (double)(1L << 30)).ToString("0.0", Invariant) + " GB"
      : (bytes / (double)(1L << 20)).ToString("0.0", Invariant) + " MB";

  private static string Duration(TimeSpan duration) =>
    ((int)duration.TotalHours).ToString(Invariant) + ":" + duration.Minutes.ToString("D2", Invariant) + ":" + duration.Seconds.ToString("D2", Invariant);
}