using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Scrinium.Core.Ingestion;
using Scrinium.DocumentGenerator.Samples;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class SampleCorpusTests
{
  private const int Seed = 1;

  // The whole set at the default count, built once: the checks below read its metadata and lines, not its bytes.
  private static readonly Lazy<IReadOnlyList<SampleDocument>> Set1000 = new(() => [.. SampleCorpus.Enumerate(Seed, 1000)]);

  private static readonly SampleFormat[] ScanFormats = [SampleFormat.Tiff, SampleFormat.Jpeg, SampleFormat.Png, SampleFormat.Pdf];

  private static IReadOnlyList<SampleDocument> Set => Set1000.Value;

  private static IEnumerable<SampleDocument> Core => Set.Take(SampleCore.Size);

  private static IEnumerable<SampleDocument> Background => Set.Skip(SampleCore.Size);

  [Fact]
  public void Document_SameSeed_GivesByteIdenticalTextPdfs()
  {
    foreach (int number in TextPdfNumbers(5))
    {
      byte[] first = SampleWriter.Bytes(SampleCorpus.Document(Seed, number));
      byte[] second = SampleWriter.Bytes(SampleCorpus.Document(Seed, number));

      Assert.Equal(first, second);
    }
  }

  [Fact]
  public void Document_OtherSeed_GivesDifferentTextPdfs()
  {
    foreach (int number in TextPdfNumbers(5))
    {
      byte[] first = SampleWriter.Bytes(SampleCorpus.Document(Seed, number));
      byte[] other = SampleWriter.Bytes(SampleCorpus.Document(Seed + 1, number));

      Assert.NotEqual(first, other);
    }
  }

  [Theory]
  [InlineData(1)]
  [InlineData(57)]
  [InlineData(100)]
  [InlineData(101)]
  [InlineData(999)]
  public void Document_Number_EqualsThatDocumentOfEnumerate(int number)
  {
    SampleDocument single = SampleCorpus.Document(Seed, number);

    Assert.Equal(Fingerprint(Set[number - 1]), Fingerprint(single));
  }

  [Fact]
  public void Enumerate_HugeCount_IsLazy()
  {
    List<SampleDocument> first = [.. SampleCorpus.Enumerate(Seed, 1_000_000).Take(5)];

    Assert.Equal([1, 2, 3, 4, 5], first.Select(d => d.Number));
  }

  [Theory]
  [InlineData(0)]
  [InlineData(1)]
  [InlineData(1000)]
  public void Enumerate_Count_YieldsThatManyDocuments(int count)
  {
    int yielded = count == 1000 ? Set.Count : SampleCorpus.Enumerate(Seed, count).Count();

    Assert.Equal(count, yielded);
  }

  [Fact]
  public void Enumerate_NegativeCount_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => SampleCorpus.Enumerate(Seed, -1));
  }

  [Theory]
  [InlineData(-0.1)]
  [InlineData(1.1)]
  [InlineData(double.NaN)]
  public void Enumerate_ScanShareOutsideZeroToOne_ThrowsArgumentOutOfRangeException(double scanShare)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => SampleCorpus.Enumerate(Seed, 10, scanShare));
  }

  [Fact]
  public void Document_NumberZero_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => SampleCorpus.Document(Seed, 0));
  }

  [Fact]
  public void Enumerate_Count100And1000_HaveTheSameCore()
  {
    List<string> small = [.. SampleCorpus.Enumerate(Seed, SampleCore.Size).Select(Fingerprint)];

    Assert.Equal(small, Core.Select(Fingerprint));
  }

  [Fact]
  public void Enumerate_EveryPage_HoldsTheMarker()
  {
    foreach (SampleDocument document in Set)
    {
      Assert.All(document.Pages, page => Assert.Contains(page, line => line.Contains(SampleVocabulary.Marker, StringComparison.Ordinal)));
    }
  }

  [Fact]
  public void Enumerate_EachNeedleWord_IsOnExactlyOnePage()
  {
    foreach (string needle in SampleVocabulary.NeedleWords)
    {
      List<(int Number, int Page)> hits = PagesWith(needle);

      SamplePlant plant = Assert.Single(SampleCore.Plants, p => p.Query == needle);
      Assert.Equal([(plant.Number, plant.Page)], hits);
    }
  }

  [Fact]
  public void Enumerate_Phrase_IsOnExactlyThreeDocuments()
  {
    Assert.Equal([9, 33, 58], DocumentsWith(SampleVocabulary.Phrase));
  }

  [Theory]
  [InlineData(SampleVocabulary.PlantedIcdCode, new[] { 5, 13, 17, 34 })]
  [InlineData(SampleVocabulary.PlantedLabToken, new[] { 19 })]
  [InlineData(SampleVocabulary.PlantedDrug, new[] { 18, 77 })]
  public void Enumerate_PlantedMedicalTerm_IsOnlyOnTheStatedDocuments(string term, int[] expected)
  {
    Assert.Equal(expected, DocumentsWith(term));
  }

  [Fact]
  public void Enumerate_PlantedLabTest_IsFlaggedHigh()
  {
    string row = Assert.Single(Set[18].AllLines, line => line.Contains(SampleVocabulary.PlantedLabToken, StringComparison.Ordinal));

    Assert.EndsWith("\tH", row, StringComparison.Ordinal);
  }

  [Fact]
  public void Enumerate_TextFiles_HaveExactlyOneIdenticalBytesDuplicate()
  {
    // Scans are left out: rendering them is slow, and none of them is the duplicate.
    List<IGrouping<string, int>> duplicates =
    [
      .. Core.Where(d => !d.Scanned)
        .GroupBy(d => Convert.ToHexString(SHA256.HashData(SampleWriter.Bytes(d))), d => d.Number)
        .Where(g => g.Count() > 1),
    ];

    IGrouping<string, int> duplicate = Assert.Single(duplicates);
    Assert.Equal([SampleCore.DuplicateOf, SampleCore.DuplicateNumber], duplicate.Order());
    Assert.NotEqual(Set[SampleCore.DuplicateOf - 1].FileName, Set[SampleCore.DuplicateNumber - 1].FileName);
  }

  [Fact]
  public void Enumerate_DefaultScanShare_ScansAreOnlyInTheCoreAndMixed()
  {
    List<SampleDocument> scans = [.. Set.Where(d => d.Scanned)];

    Assert.InRange(scans.Count, 8, 12);
    Assert.All(scans, d => Assert.True(d.Number <= SampleCore.Size));
    Assert.Contains(scans, d => d.Industry == SampleIndustry.Business);
    Assert.Contains(scans, d => d.Industry == SampleIndustry.Medical);
    Assert.Equal(ScanFormats.Order(), scans.Select(d => d.Format).Distinct().Order());
  }

  [Fact]
  public void Enumerate_SomeNeedleWord_IsOnlyOnAScannedPage()
  {
    Assert.Contains(SampleVocabulary.NeedleWords, needle => PagesWith(needle).All(hit => Set[hit.Number - 1].Scanned));
  }

  [Fact]
  public void Enumerate_EachCorePatient_IsInThreeToSixDocuments()
  {
    foreach (CorePatient patient in SampleVocabulary.CorePatients)
    {
      string id = SampleCore.PatientId(patient.Index);

      List<SampleDocument> documents = [.. Set.Where(d => d.PatientId == id)];

      Assert.InRange(documents.Count, 3, 6);
      Assert.True(documents.Select(d => d.Group).Distinct().Count() > 1, id + " should be in more than one bundle");
    }
  }

  [Fact]
  public void Enumerate_MedicalShare_IsAboutHalf()
  {
    int medical = Set.Count(d => d.Industry == SampleIndustry.Medical);

    Assert.InRange(medical, 450, 550);
    Assert.Equal(50, Core.Count(d => d.Industry == SampleIndustry.Medical));
  }

  [Fact]
  public void Enumerate_MedicalDocuments_AreMarkedSyntheticOnEveryPage()
  {
    Regex patientId = new(@"^SYN-MRN-\d{6}$");
    foreach (SampleDocument document in Set.Where(d => d.Industry == SampleIndustry.Medical))
    {
      Assert.All(document.Pages, page => Assert.Contains(SampleVocabulary.MedicalBanner, page));
      Assert.NotNull(document.PatientId);
      Assert.Matches(patientId, document.PatientId);
    }
  }

  [Fact]
  public void Enumerate_BusinessDocuments_HaveNoPatient()
  {
    Assert.All(Set.Where(d => d.Industry == SampleIndustry.Business), d => Assert.Null(d.PatientId));
  }

  [Fact]
  public void Enumerate_DocumentInfo_IsMostlySetWithAuthorsAndDatesInRange()
  {
    List<SampleDocument> canCarry = [.. Set.Where(d => SampleFormats.CanCarryInfo(d.Format) && !d.Scanned)];
    int without = canCarry.Count(d => d.Info is null);
    DateTimeOffset earliest = new(SampleFaker.EarliestDate, TimeSpan.Zero);
    DateTimeOffset latest = new(SampleFaker.ReferenceDate.AddDays(1), TimeSpan.Zero);

    Assert.InRange(without, canCarry.Count * 5 / 100, canCarry.Count * 15 / 100);
    Assert.All(Set.Select(d => d.Info).OfType<SyntheticDocumentInfo>(), info =>
    {
      Assert.False(string.IsNullOrWhiteSpace(info.Author));
      DateTimeOffset created = Assert.NotNull(info.Created);
      DateTimeOffset modified = Assert.NotNull(info.Modified);
      Assert.InRange(created, earliest, latest);
      Assert.InRange(modified, created, latest);
    });
    Assert.InRange(Authors(Core), 2, 12);
    Assert.InRange(Authors(Background), 13, 40);
  }

  [Fact]
  public void Enumerate_PageCounts_AreWithinBounds()
  {
    Assert.All(Set, d => Assert.InRange(d.PageCount, 1, 60));
    Assert.Equal(3, Core.Count(d => d.PageCount >= 25));
    Assert.InRange(Set.Average(d => d.PageCount), 2.0, 6.0);
  }

  [Fact]
  public void Enumerate_Groups_AreConsecutiveWithTheFirstFirst()
  {
    foreach (IGrouping<int, SampleDocument> group in Set.GroupBy(d => d.Group))
    {
      List<SampleDocument> members = [.. group];

      Assert.InRange(members.Count, 1, 3);
      Assert.Equal(group.Key, members[0].Number);
      Assert.Equal(Enumerable.Range(group.Key, members.Count), members.Select(d => d.Number));
      Assert.Equal(Enumerable.Range(1, members.Count), members.Select(d => d.GroupPosition));
    }
  }

  [Fact]
  public void Enumerate_Groups_GiveAboutThreeQuartersOfABundlePerDocument()
  {
    int bundles = Set.Count(d => d.CreatesBundle);

    Assert.InRange(bundles, 700, 850);
    Assert.InRange(Core.Count(d => d.CreatesBundle), 70, 85);
  }

  [Fact]
  public void Enumerate_References_AreUnique()
  {
    Assert.Equal(Set.Count, Set.Select(d => d.Reference).Distinct(StringComparer.Ordinal).Count());
  }

  [Fact]
  public void Enumerate_FileNamesAndContentTypes_PassUploadValidation()
  {
    // An upload's header is checked with the type; this checks the name and type against a header of the right kind.
    Dictionary<SampleFormat, byte[]> headers = SampleHeaders();

    Assert.All(Set, d => Assert.Null(UploadValidator.Validate(1000, d.ContentType, d.FileName, headers[d.Format])));
  }

  [Fact]
  public void Bytes_SampleOfEachFormat_PassesUploadValidation()
  {
    foreach (SampleDocument document in SampleOfEachFormat())
    {
      byte[] bytes = SampleWriter.Bytes(document);

      Assert.Null(UploadValidator.Validate(bytes.Length, document.ContentType, document.FileName, bytes));
      Assert.True(FileSignature.Matches(bytes, document.ContentType), document.FileName);
    }
  }

  [Fact]
  public void Enumerate_FormatShares_AreWithinTheStatedRanges()
  {
    List<SampleDocument> background = [.. Background];
    Dictionary<SampleFormat, int> core = Core.GroupBy(d => d.Format).ToDictionary(g => g.Key, g => g.Count());

    Assert.InRange(Share(background, SampleFormat.Pdf), 0.65, 0.85);
    Assert.InRange(Share(background, SampleFormat.Docx), 0.07, 0.17);
    Assert.InRange(Share(background, SampleFormat.Xlsx), 0.02, 0.08);
    Assert.InRange(Share(background, SampleFormat.Txt), 0.01, 0.06);
    Assert.All(SampleFormats.All, format => Assert.True(core.GetValueOrDefault(format) >= 2, format + " should be in the core at least twice"));
  }

  [Fact]
  public void Enumerate_AccentedName_IsOnlyInTheStatedDocxAndTxt()
  {
    List<SampleDocument> documents = [.. Set.Where(d => d.AllLines.Any(line => line.Contains(SampleVocabulary.AccentedName, StringComparison.Ordinal)))];

    Assert.Equal([30, 71], documents.Select(d => d.Number));
    Assert.Equal([SampleFormat.Docx, SampleFormat.Txt], documents.Select(d => d.Format).Order());
  }

  [Fact]
  public void Enumerate_ConvertedNeedles_AreOnlyInASpreadsheetAndAPresentation()
  {
    List<SampleFormat> formats = [.. SampleCore.ExpectedSearches(SampleCore.Size).Where(s => s.Kind == "converted").Select(s => Set[s.Documents[0] - 1].Format)];

    Assert.Contains(formats, f => f == SampleFormat.Xlsx);
    Assert.Contains(formats, f => f == SampleFormat.Pptx);
  }

  [Fact]
  public void Enumerate_Background_HoldsNoCoreTarget()
  {
    List<string> reserved =
    [
      .. SampleVocabulary.NeedleWords,
      SampleVocabulary.Phrase,
      SampleVocabulary.PlantedIcdCode,
      SampleVocabulary.PlantedLabToken,
      SampleVocabulary.PlantedDrug,
      "Brönnimann",
      .. SampleVocabulary.CorePatients.Select(p => p.LastName),
      .. SampleVocabulary.CorePatients.Select(p => SampleCore.PatientId(p.Index)),
    ];

    foreach (SampleDocument document in Background)
    {
      string text = string.Join('\n', document.AllLines) + "\n" + document.FileName + "\n" + document.Info?.Keywords;
      Assert.All(reserved, term => Assert.False(WordIn(text, term), term + " is in background document " + document.Number));
    }
  }

  [Fact]
  public void Enumerate_GeneratedNamesAndCompanies_NeverHoldACoreTarget()
  {
    // Everything Bogus makes goes into the text; core targets may only be where the core plants or assigns them.
    List<string> reserved = [.. SampleVocabulary.NeedleWords, .. SampleVocabulary.CorePatients.Select(p => p.LastName)];
    foreach (SampleDocument document in Set)
    {
      string text = string.Join('\n', document.AllLines);
      foreach (string term in reserved)
      {
        bool planted = SampleCore.Plants.Any(p => p.Number == document.Number && p.Query == term);
        bool patient = SampleVocabulary.CorePatients.Any(p => p.LastName == term && document.PatientId == SampleCore.PatientId(p.Index));
        Assert.True(planted || patient || !WordIn(text, term), term + " came out of generated text in document " + document.Number);
      }
    }
  }

  [Fact]
  public void Enumerate_ScanShare_MakesThatShareOfTheBackgroundScans()
  {
    List<SampleDocument> background = [.. SampleCorpus.Enumerate(Seed, 2000, 0.1).Skip(SampleCore.Size)];

    double share = background.Count(d => d.Scanned) / (double)background.Count;

    Assert.InRange(share, 0.08, 0.12);
  }

  [Fact]
  public void Enumerate_ScanShare_DoesNotChangeTheDocumentsThatStayText()
  {
    List<SampleDocument> scanned = [.. SampleCorpus.Enumerate(Seed, 400, 0.5)];

    Assert.All(scanned.Where(d => !d.Scanned), d => Assert.Equal(Fingerprint(Set[d.Number - 1]), Fingerprint(d)));
  }

  [Fact]
  public void Enumerate_Fast_MakesEveryBackgroundDocumentAOnePageTextPdf()
  {
    List<SampleDocument> background = [.. SampleCorpus.Enumerate(Seed, 1000, fast: true).Skip(SampleCore.Size)];

    Assert.All(background, d =>
    {
      Assert.Equal(SampleFormat.Pdf, d.Format);
      Assert.False(d.Scanned);
      Assert.Equal(1, d.PageCount);
      Assert.EndsWith(".pdf", d.FileName, StringComparison.Ordinal);
      // Enough letters and digits that the Ocr stage keeps the text layer (Processing:Ocr:MinTextLayerChars, 20).
      Assert.True(d.AllLines.Sum(line => line.Count(char.IsLetterOrDigit)) >= 100, d.FileName);
    });
  }

  [Fact]
  public void Enumerate_Fast_KeepsTheCoreAndTheGroups()
  {
    List<SampleDocument> fast = [.. SampleCorpus.Enumerate(Seed, 1000, fast: true)];

    Assert.Equal(Core.Select(Fingerprint), fast.Take(SampleCore.Size).Select(Fingerprint));
    Assert.Equal(Set.Select(d => (d.Group, d.Uploader, d.Industry)), fast.Select(d => (d.Group, d.Uploader, d.Industry)));
  }

  [Fact]
  public void Enumerate_Fast_GivesDistinctFiles()
  {
    List<byte[]> files = [.. SampleCorpus.Enumerate(Seed, 300, fast: true).Skip(SampleCore.Size).Select(SampleWriter.Bytes)];

    Assert.Equal(files.Count, files.Select(f => Convert.ToHexString(SHA256.HashData(f))).Distinct().Count());
  }

  [Fact]
  public void Enumerate_FastWithScanShare_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => SampleCorpus.Enumerate(Seed, 10, 0.1, fast: true));
  }

  private static List<int> TextPdfNumbers(int count) =>
    [.. Set.Where(d => d.Format == SampleFormat.Pdf && !d.Scanned).Take(count).Select(d => d.Number)];

  private static List<(int Number, int Page)> PagesWith(string term) =>
    [.. Set.SelectMany(d => d.Pages.Select((page, index) => (d.Number, Page: index + 1, Text: string.Join('\n', page)))).Where(p => WordIn(p.Text, term)).Select(p => (p.Number, p.Page))];

  private static List<int> DocumentsWith(string term) =>
    [.. Set.Where(d => WordIn(string.Join('\n', d.AllLines), term)).Select(d => d.Number)];

  private static bool WordIn(string text, string term) =>
    Regex.IsMatch(text, @"(?<![\p{L}\p{N}])" + Regex.Escape(term) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

  private static int Authors(IEnumerable<SampleDocument> documents) =>
    documents.Where(d => d.Industry == SampleIndustry.Business).Select(d => d.Info?.Author).OfType<string>().Distinct().Count();

  private static double Share(List<SampleDocument> documents, SampleFormat format) => documents.Count(d => d.Format == format) / (double)documents.Count;

  // The first text document of each format, plus one scan of each scan format.
  private static IEnumerable<SampleDocument> SampleOfEachFormat() =>
    Set.Where(d => !d.Scanned).GroupBy(d => d.Format).Select(g => g.First())
      .Concat(Core.Where(d => d.Scanned).GroupBy(d => d.Format).Select(g => g.OrderBy(d => d.PageCount).First()));

  private static Dictionary<SampleFormat, byte[]> SampleHeaders() =>
    Set.Where(d => !d.Scanned).GroupBy(d => d.Format).ToDictionary(g => g.Key, g => SampleWriter.Bytes(g.First()))
      .Concat(new Dictionary<SampleFormat, byte[]>
      {
        [SampleFormat.Tiff] = [0x49, 0x49, 0x2A, 0x00, 0, 0, 0, 0],
        [SampleFormat.Jpeg] = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0],
        [SampleFormat.Png] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
      })
      .ToDictionary(p => p.Key, p => p.Value);

  internal static string Fingerprint(SampleDocument document) =>
    string.Join(
      '|',
      document.Number,
      document.FileName,
      document.Format,
      document.Kind,
      document.Uploader,
      document.Group,
      document.GroupPosition,
      document.Scanned,
      document.Title,
      document.PatientId,
      document.Reference,
      document.Info,
      string.Join('\u001e', document.Pages.Select(page => string.Join('\u001f', page))));
}