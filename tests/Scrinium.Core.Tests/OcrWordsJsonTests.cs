using System.IO.Compression;
using System.Text;
using Scrinium.Core.Ingestion;

namespace Scrinium.Core.Tests;

public sealed class OcrWordsJsonTests
{
  private static readonly OcrPage Page = new(
    2550,
    3300,
    [
      new OcrLine(new OcrBox(300, 400, 1200, 440), 0.0015, -7.5, 38.68, 0, [new OcrWord("Größe", new OcrBox(300, 400, 520, 433), 96), new OcrWord("\"quoted\"", new OcrBox(540, 400, 1200, 433), 41)]),
      new OcrLine(new OcrBox(2400, 600, 2440, 1200), 0, 0, 30, 90, [new OcrWord("Sideways", new OcrBox(2400, 600, 2440, 1200), 88)]),
    ]);

  [Fact]
  public void Deserialize_WhatSerializeWrote_GivesTheSamePage()
  {
    OcrPage read = OcrWordsJson.Deserialize(OcrWordsJson.Serialize(Page));

    Assert.Equal((Page.Width, Page.Height), (read.Width, read.Height));
    Assert.Equal(Page.Lines.Count, read.Lines.Count);
    for (int i = 0; i < Page.Lines.Count; i++)
    {
      Assert.Equal(Page.Lines[i] with { Words = [] }, read.Lines[i] with { Words = [] });
      Assert.Equal(Page.Lines[i].Words, read.Lines[i].Words);
    }
  }

  [Theory]
  [InlineData(20.6)]
  [InlineData(-3.2)]
  [InlineData(0)]
  public void Deserialize_PageWithSkew_KeepsTheSkew(double degrees)
  {
    OcrPage read = OcrWordsJson.Deserialize(OcrWordsJson.Serialize(Page with { SkewDegrees = degrees }));

    Assert.Equal(degrees, read.SkewDegrees);
  }

  [Fact]
  public void Serialize_Page_IsGzippedCompactJson()
  {
    byte[] stored = OcrWordsJson.Serialize(Page);

    string json;
    using (GZipStream gzip = new(new MemoryStream(stored), CompressionMode.Decompress))
    using (StreamReader reader = new(gzip, Encoding.UTF8))
    {
      json = reader.ReadToEnd();
    }

    Assert.StartsWith("""{"w":2550,"h":3300,"l":[{"b":[300,400,1200,440],""", json, StringComparison.Ordinal);
    Assert.Contains("""["Sideways",2400,600,2440,1200,88]""", json, StringComparison.Ordinal);
  }

  [Fact]
  public void Deserialize_EmptyPage_GivesAnEmptyPage()
  {
    OcrPage read = OcrWordsJson.Deserialize(OcrWordsJson.Serialize(OcrPage.Empty));

    Assert.Equal((0, 0), (read.Width, read.Height));
    Assert.Empty(read.Lines);
  }

  [Theory]
  [InlineData(new byte[] { 1, 2, 3 })]
  [InlineData(new byte[0])]
  public void Deserialize_NotGzip_ThrowsFormatException(byte[] stored)
  {
    Assert.Throws<FormatException>(() => OcrWordsJson.Deserialize(stored));
  }

  [Theory]
  [InlineData("""{"w":1}""")]
  [InlineData("""{"w":1,"h":1,"l":[{"b":[1,2],"s":0,"o":0,"x":0,"a":0,"w":[]}]}""")]
  [InlineData("not json")]
  public void Deserialize_GzipOfAnotherShape_ThrowsFormatException(string json)
  {
    using (MemoryStream compressed = new())
    {
      using (GZipStream gzip = new(compressed, CompressionLevel.Fastest, leaveOpen: true))
      {
        gzip.Write(Encoding.UTF8.GetBytes(json));
      }

      Assert.Throws<FormatException>(() => OcrWordsJson.Deserialize(compressed.ToArray()));
    }
  }

  [Fact]
  public void SerializeAndDeserialize_Null_ThrowArgumentNull()
  {
    Assert.Throws<ArgumentNullException>(() => OcrWordsJson.Serialize(null!)); // Null is the case under test.
    Assert.Throws<ArgumentNullException>(() => OcrWordsJson.Deserialize(null!)); // Null is the case under test.
  }
}