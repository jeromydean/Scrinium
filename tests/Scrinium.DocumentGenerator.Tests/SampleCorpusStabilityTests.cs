using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

[Collection(ProcessWideState.Name)]
public sealed class SampleCorpusStabilityTests
{
  private const int Seed = 1;

  // Text documents of different kinds and formats, core and background.
  private static readonly int[] GoldenNumbers = [1, 30, 44, 150, 777];

  // The names and SHA-256 of the golden documents' bytes for seed 1 with the pinned Bogus version.
  private static readonly string[] GoldenValues =
  [
    "purchase-order-PO-2025-000001-macgyver-crona.pdf 37C24E09795F46339E678278A334EF01EC3B9C7F430871F1D145644338A37004",
    "letter-LTR-2024-000030-kiehn-inc.docx 0506F1B8635BE06A08DF25FFD70CF5383B86B200CE50B22E512EEBDCB454601B",
    "meeting-minutes-MIN-2023-000044-mccullough-ledner.pdf 84816FCDEBF41829F79F9272BD37AC8FD274D8CED9021CBD7C5F3DB9FC5593DB",
    "inspection-report-INSP-2025-000150-will-johnston.docx 5D4A9B7A4D879FDDAE2EC0E8D53D29317B7227EBC8D82625750A0A25E11B7A73",
    "invoice-INV-2026-000777-ryan-ferry.pdf 40A77EE389A58353B1E0CA561E9E22401588A002550B96BA1D989FA1479B07CD",
  ];

  // Bogus's process-wide clock. Bogus marks it obsolete, so it is reached by reflection: the test sets it only to show
  // that nothing in the set reads it.
  private static readonly FieldInfo BogusClockField =
    typeof(Bogus.DataSets.Date).GetField("SystemClock", BindingFlags.Public | BindingFlags.Static)
    ?? throw new InvalidOperationException("Bogus.DataSets.Date.SystemClock no longer exists; update this test.");

  private static Func<DateTime> BogusClock
  {
    get => (Func<DateTime>)(BogusClockField.GetValue(null) ?? throw new InvalidOperationException("Bogus's clock is not set."));
    set => BogusClockField.SetValue(null, value);
  }

  [Fact]
  public void Document_BogusClockAndCurrentCulture_DoNotChangeTheBytes()
  {
    Func<DateTime> clock = BogusClock;
    CultureInfo culture = CultureInfo.CurrentCulture;
    CultureInfo uiCulture = CultureInfo.CurrentUICulture;
    try
    {
      BogusClock = () => new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
      List<string> first = Hashes();
      BogusClock = () => new DateTime(2039, 7, 8, 9, 10, 11, DateTimeKind.Utc);
      CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
      CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
      List<string> second = Hashes();

      Assert.Equal(first, second);
    }
    finally
    {
      BogusClock = clock;
      CultureInfo.CurrentCulture = culture;
      CultureInfo.CurrentUICulture = uiCulture;
    }
  }

  [Fact]
  public void Document_GoldenDocuments_KeepTheirNamesAndBytes()
  {
    List<string> actual = Hashes();

    Assert.True(
      GoldenValues.SequenceEqual(actual),
      "The sample set changed (a Bogus upgrade or a generator change). If that is intended, replace GoldenValues with:\n"
      + string.Join('\n', actual.Select(v => "    \"" + v + "\","))
      + "\nand note the change in the task notes.");
  }

  private static List<string> Hashes() =>
    [
      .. GoldenNumbers.Select(number => SampleCorpus.Document(Seed, number))
        .Select(d => d.FileName + " " + Convert.ToHexString(SHA256.HashData(SampleWriter.Bytes(d)))),
    ];
}