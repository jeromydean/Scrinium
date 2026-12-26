using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Scrinium.Core.Ingestion;
using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class SampleExporterTests : IDisposable
{
  // Documents 1 to 10 are text files, so these exports render no scans.
  private const int Small = 10;

  private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

  private readonly InMemorySampleFileSink _sink = new();
  private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
  private readonly StringWriter _output = new();

  [Fact]
  public async Task ExportAsync_1001Documents_FillsOneFolderPerThousand()
  {
    int exit = await ExportAsync(new SeedOptions { Count = 1001, OutputFolder = "out" });

    List<string> files = [.. _sink.Files.Keys.Where(p => p.StartsWith("files/", StringComparison.Ordinal))];
    Assert.Equal(0, exit);
    Assert.Equal(1001, files.Count);
    Assert.Equal(1000, files.Count(p => p.StartsWith("files/000001-001000/", StringComparison.Ordinal)));
    Assert.Equal("files/001001-002000/001001-" + SampleCorpus.Document(1, 1001).FileName, Assert.Single(files, p => p.StartsWith("files/001001-002000/", StringComparison.Ordinal)));
    Assert.Equal(_sink.Files[SampleExporter.PathFor(SampleCorpus.Document(1, SampleCore.DuplicateOf))], _sink.Files[SampleExporter.PathFor(SampleCorpus.Document(1, SampleCore.DuplicateNumber))]);
    Assert.Contains("Written 1001 documents", _output.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task ExportAsync_Manifest_MatchesTheDocumentsAndTheirBytes()
  {
    await ExportAsync(new SeedOptions { Count = Small, OutputFolder = "out" });

    IReadOnlyList<ManifestRow> rows = Manifest();
    Assert.Equal(Enumerable.Range(1, Small), rows.Select(r => r.Number));
    foreach (ManifestRow row in rows)
    {
      SampleDocument document = SampleCorpus.Document(1, row.Number);
      byte[] bytes = _sink.Files[row.Path];
      Assert.Equal(SampleExporter.PathFor(document), row.Path);
      Assert.Equal(bytes.Length, row.Bytes);
      Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), row.Sha256);
      Assert.Equal(SampleFormats.Extension(document.Format), row.Format);
      Assert.Equal(document.ContentType, row.ContentType);
      Assert.Equal(document.FileName, row.OriginalFileName);
      Assert.Equal((document.Group, document.GroupPosition, document.PageCount), (row.Group, row.GroupPosition, row.Pages));
      Assert.Equal(
        document.Barcode is { } barcode ? (BarcodeTypes.NameOf(barcode.Type), barcode.Value, barcode.Page.ToString(CultureInfo.InvariantCulture)) : ("", "", ""),
        (row.BarcodeType, row.BarcodeValue, row.BarcodePage));
    }
  }

  [Fact]
  public async Task ExportAsync_Count100_WritesEveryPlantedTarget()
  {
    await ExportAsync(new SeedOptions { Count = 100, OutputFolder = "out" });

    List<ExpectedSearch> searches = ExpectedSearches();
    Assert.Equal(SampleCore.ExpectedSearches(100).Select(Describe), searches.Select(Describe));
    Assert.Contains(searches, s => s.Query == "zephyrine" && s.Pages[12].SequenceEqual([7]));
  }

  [Fact]
  public async Task ExportAsync_Count50_LeavesOutTargetsBeyondTheSet()
  {
    await ExportAsync(new SeedOptions { Count = 50, OutputFolder = "out" });

    List<ExpectedSearch> searches = ExpectedSearches();
    Assert.NotEmpty(searches);
    Assert.All(searches, s => Assert.All(s.Documents, n => Assert.InRange(n, 1, 50)));
    Assert.DoesNotContain(searches, s => s.Query == "glimmerholt");
  }

  [Fact]
  public async Task ExportAsync_SecondRun_WritesNoDocumentAgain()
  {
    SeedOptions options = new() { Count = Small, OutputFolder = "out" };
    await ExportAsync(options);
    _sink.Writes.Clear();

    int exit = await ExportAsync(options);

    Assert.Equal(0, exit);
    Assert.DoesNotContain(_sink.Writes, p => p.StartsWith("files/", StringComparison.Ordinal));
    Assert.Equal(Small, Manifest().Count);
    Assert.Contains("(10 already there)", _output.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task ExportAsync_FileWithWrongBytes_IsRewritten()
  {
    SeedOptions options = new() { Count = Small, OutputFolder = "out" };
    await ExportAsync(options);
    string path = SampleExporter.PathFor(SampleCorpus.Document(1, 3));
    byte[] good = _sink.Files[path];
    _sink.Put(path, [.. good.Select(b => (byte)~b)]);
    _sink.Writes.Clear();

    await ExportAsync(options);

    Assert.Equal([path], _sink.Writes.Where(p => p.StartsWith("files/", StringComparison.Ordinal)));
    Assert.Equal(good, _sink.Files[path]);
    Assert.Equal(Small, Manifest().Count);
  }

  [Fact]
  public async Task ExportAsync_LargerCount_ExtendsAnEarlierExport()
  {
    await ExportAsync(new SeedOptions { Count = 5, OutputFolder = "out" });
    _sink.Writes.Clear();

    await ExportAsync(new SeedOptions { Count = Small, OutputFolder = "out" });

    Assert.Equal(5, _sink.Writes.Count(p => p.StartsWith("files/", StringComparison.Ordinal)));
    Assert.Equal(Enumerable.Range(1, Small), Manifest().Select(r => r.Number));
  }

  [Fact]
  public async Task ExportAsync_OtherSeedWithoutForce_IsRefused()
  {
    await ExportAsync(new SeedOptions { Count = 3, OutputFolder = "out" });
    _sink.Writes.Clear();

    int exit = await ExportAsync(new SeedOptions { Count = 3, Seed = 2, OutputFolder = "out" });

    Assert.Equal(1, exit);
    Assert.Empty(_sink.Writes);
    Assert.Contains("pass -Force", _output.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task ExportAsync_Fast_RecordsFastInTheExportInfo()
  {
    int exit = await ExportAsync(new SeedOptions { Count = 3, Fast = true, OutputFolder = "out" });

    Assert.Equal(0, exit);
    Assert.True(JsonSerializer.Deserialize<ExportInfo>(_sink.Files[SampleExporter.ExportInfoFile], Json)?.Fast);
  }

  [Fact]
  public async Task ExportAsync_FastOverAMixedExportWithoutForce_IsRefused()
  {
    await ExportAsync(new SeedOptions { Count = 3, OutputFolder = "out" });
    _sink.Writes.Clear();

    int exit = await ExportAsync(new SeedOptions { Count = 3, Fast = true, OutputFolder = "out" });

    Assert.Equal(1, exit);
    Assert.Empty(_sink.Writes);
    Assert.Contains("pass -Force", _output.ToString(), StringComparison.Ordinal);
  }

  [Fact]
  public async Task ExportAsync_OtherSeedWithForce_ReplacesOnlyTheExportsOwnFiles()
  {
    await ExportAsync(new SeedOptions { Count = 3, OutputFolder = "out" });
    _sink.Put("notes.txt", Encoding.UTF8.GetBytes("mine"));
    string oldFirst = SampleExporter.PathFor(SampleCorpus.Document(1, 1));

    int exit = await ExportAsync(new SeedOptions { Count = 3, Seed = 2, Force = true, OutputFolder = "out" });

    Assert.Equal(0, exit);
    Assert.True(_sink.Files.ContainsKey("notes.txt"));
    Assert.Equal(SampleExporter.PathFor(SampleCorpus.Document(2, 1)) == oldFirst, _sink.Files.ContainsKey(oldFirst));
    Assert.Equal(3, _sink.Files.Keys.Count(p => p.StartsWith("files/", StringComparison.Ordinal)));
    Assert.Equal(2, JsonSerializer.Deserialize<ExportInfo>(_sink.Files[SampleExporter.ExportInfoFile], Json)?.Seed);
  }

  [Fact]
  public async Task ExportAsync_FolderWithOtherFiles_IsRefusedAndLeftAlone()
  {
    _sink.Put("holiday.jpg", [1, 2, 3]);

    int exit = await ExportAsync(new SeedOptions { Count = 3, Force = true, OutputFolder = "out" });

    Assert.Equal(1, exit);
    Assert.Empty(_sink.Writes);
    Assert.Equal(["holiday.jpg"], _sink.Files.Keys);
  }

  [Fact]
  public async Task ExportAsync_RealFolder_WritesTheFilesToDisk()
  {
    string folder = Path.Combine(Path.GetTempPath(), "scrinium-export-" + Guid.NewGuid().ToString("N"));
    try
    {
      SampleExporter exporter = new(new FileSampleFileSink(folder), _time, _output);

      int exit = await exporter.ExportAsync(new SeedOptions { Count = 3, OutputFolder = folder }, "test", TestContext.Current.CancellationToken);

      Assert.Equal(0, exit);
      string first = Path.Combine(folder, "files", "000001-001000", "000001-" + SampleCorpus.Document(1, 1).FileName);
      Assert.Equal(SampleWriter.Bytes(SampleCorpus.Document(1, 1)), await File.ReadAllBytesAsync(first, TestContext.Current.CancellationToken));
      Assert.Equal(4, File.ReadAllLines(Path.Combine(folder, SampleExporter.ManifestFile)).Length);
      Assert.True(File.Exists(Path.Combine(folder, SampleExporter.ReadmeFile)));
    }
    finally
    {
      if (Directory.Exists(folder))
      {
        Directory.Delete(folder, recursive: true);
      }
    }
  }

  [Theory]
  [InlineData(1, "000001-001000")]
  [InlineData(1000, "000001-001000")]
  [InlineData(1001, "001001-002000")]
  [InlineData(100000, "099001-100000")]
  public void FolderFor_Number_IsItsThousandBlock(int number, string folder)
  {
    Assert.Equal(folder, SampleExporter.FolderFor(number));
  }

  public void Dispose() => _output.Dispose();

  private Task<int> ExportAsync(SeedOptions options) =>
    new SampleExporter(_sink, _time, _output).ExportAsync(options, "Scrinium.DocumentGenerator seed --output out", TestContext.Current.CancellationToken);

  private IReadOnlyList<ManifestRow> Manifest() => ManifestCsv.Parse(Encoding.UTF8.GetString(_sink.Files[SampleExporter.ManifestFile]));

  private List<ExpectedSearch> ExpectedSearches() =>
    JsonSerializer.Deserialize<List<ExpectedSearch>>(_sink.Files[SampleExporter.ExpectedSearchesFile], Json) ?? [];

  private static string Describe(ExpectedSearch search) =>
    search.Query + "|" + search.Kind + "|" + string.Join(',', search.Documents) + "|"
    + string.Join(';', search.Pages.OrderBy(p => p.Key).Select(p => p.Key + ":" + string.Join(',', p.Value)));
}