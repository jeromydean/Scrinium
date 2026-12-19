using System.Text;

namespace Scrinium.Desktop.Tests.Viewer;

/// <summary>
/// The synthetic PDFs under <c>Viewer/Fixtures</c> are used to check the viewer by eye (VIEW-1, UI-7).
/// These tests keep each one shaped so pdf.js has to ask for the optional asset it is meant to exercise.
/// </summary>
public class ViewerFixturesTests
{
  private static readonly string FixturesDirectory = Path.Combine(AppContext.BaseDirectory, "Viewer", "Fixtures");

  [Theory]
  [InlineData("1-jpx-image.pdf", "/Filter /JPXDecode")]
  [InlineData("2-jbig2-image.pdf", "/Filter /JBIG2Decode")]
  [InlineData("3-cjk-text.pdf", "/Encoding /UniJIS-UCS2-H")]
  [InlineData("4-symbol-font.pdf", "/BaseFont /Symbol")]
  public void Fixture_Always_IsAPdfWithItsFeature(string fileName, string feature)
  {
    string text = ReadLatin1(fileName);

    Assert.StartsWith("%PDF-", text, StringComparison.Ordinal);
    Assert.EndsWith("%%EOF\n", text, StringComparison.Ordinal);
    Assert.Contains(feature, text, StringComparison.Ordinal);
  }

  [Theory]
  [InlineData("3-cjk-text.pdf")]
  [InlineData("4-symbol-font.pdf")]
  public void FontFixture_Always_EmbedsNoFont(string fileName)
  {
    string text = ReadLatin1(fileName);

    Assert.DoesNotContain("/FontFile", text, StringComparison.Ordinal);
  }

  [Fact]
  public void Jbig2Fixture_Always_UsesAnMmrGenericRegion()
  {
    byte[] pdf = File.ReadAllBytes(Path.Combine(FixturesDirectory, "2-jbig2-image.pdf"));
    int image = IndexOf(pdf, 0, "/JBIG2Decode"u8);
    int start = IndexOf(pdf, image, "stream\n"u8) + "stream\n".Length;

    // Segment 0: page information (type 48); segment 1: immediate generic region (type 38).
    Assert.Equal(48, pdf[start + 4]);
    int second = start + 11 + 19;
    Assert.Equal(38, pdf[second + 4]);
    // Generic region flags follow the 17-byte region information; bit 0 is MMR.
    Assert.Equal(1, pdf[second + 11 + 17] & 1);
  }

  private static string ReadLatin1(string fileName) =>
    Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(FixturesDirectory, fileName)));

  private static int IndexOf(byte[] data, int from, ReadOnlySpan<byte> value)
  {
    int index = data.AsSpan(from).IndexOf(value);
    Assert.True(index >= 0);
    return from + index;
  }
}