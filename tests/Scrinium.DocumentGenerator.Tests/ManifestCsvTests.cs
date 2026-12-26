using Scrinium.DocumentGenerator.Samples;

namespace Scrinium.DocumentGenerator.Tests;

public sealed class ManifestCsvTests
{
  private static readonly ManifestRow Row = new(
    7, "files/000001-001000/000007-a.pdf", "a.pdf", "pdf", "application/pdf", 1234, "ab12", 3, false, "Invoice", "business", 7, 1, "user",
    "Title, with \"quotes\"\nand a line break", "Jane Doe", "2025-01-02T03:04:05Z", string.Empty, "code128", "INV-2025-000007", "2");

  [Fact]
  public void Row_ValueWithCommaQuoteAndNewline_RoundTrips()
  {
    IReadOnlyList<ManifestRow> rows = ManifestCsv.Parse(ManifestCsv.Header + ManifestCsv.Row(Row));

    Assert.Equal(Row, Assert.Single(rows));
  }

  [Fact]
  public void Row_ValueWithComma_IsQuotedWithDoubledQuotes()
  {
    string line = ManifestCsv.Row(Row);

    Assert.Contains("\"Title, with \"\"quotes\"\"\nand a line break\"", line, StringComparison.Ordinal);
    Assert.EndsWith("\r\n", line, StringComparison.Ordinal);
  }

  [Fact]
  public void Header_HasEveryColumn()
  {
    Assert.Equal(ManifestCsv.Columns, Assert.Single(ManifestCsv.Records(ManifestCsv.Header)));
  }

  [Fact]
  public void Parse_LastRecordCutOff_SkipsIt()
  {
    string text = ManifestCsv.Header + ManifestCsv.Row(Row) + ManifestCsv.Row(Row with { Number = 8 })[..40];

    Assert.Equal([7], ManifestCsv.Parse(text).Select(r => r.Number));
  }

  [Fact]
  public void Parse_Empty_GivesNoRows()
  {
    Assert.Empty(ManifestCsv.Parse(string.Empty));
  }
}