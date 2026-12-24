using System.IO.Compression;
using System.Text.Json;

namespace Scrinium.Core.Ingestion;

/// <summary>
/// Writes and reads the stored form of an <see cref="OcrPage"/> (VIEW-2): compact, gzipped JSON, about 3–6 KB for a
/// dense page (<c>docs/benchmarks/VIEW-2.md</c>). Shape:
/// <c>{"w":2550,"h":3300,"l":[{"b":[l,t,r,b],"s":0,"o":-7,"x":40,"a":0,"w":[["word",l,t,r,b,96],…]},…]}</c>,
/// with the skew after the height (<c>"k":20.6</c>) when the page is tilted (ING-10).
/// </summary>
public static class OcrWordsJson
{
  /// <summary>The content type the blob is stored with.</summary>
  public const string ContentType = "application/gzip";

  /// <summary>Writes the page's words, gzipped.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="page"/> is null.</exception>
  public static byte[] Serialize(OcrPage page)
  {
    ArgumentNullException.ThrowIfNull(page);

    using (MemoryStream compressed = new())
    {
      using (GZipStream gzip = new(compressed, CompressionLevel.Optimal, leaveOpen: true))
      using (Utf8JsonWriter json = new(gzip))
      {
        json.WriteStartObject();
        json.WriteNumber("w", page.Width);
        json.WriteNumber("h", page.Height);
        if (page.SkewDegrees != 0)
        {
          json.WriteNumber("k", page.SkewDegrees);
        }

        json.WriteStartArray("l");
        foreach (OcrLine line in page.Lines)
        {
          json.WriteStartObject();
          json.WriteStartArray("b");
          WriteBox(json, line.Box);
          json.WriteEndArray();
          json.WriteNumber("s", line.BaselineSlope);
          json.WriteNumber("o", line.BaselineOffset);
          json.WriteNumber("x", line.XSize);
          json.WriteNumber("a", line.TextAngle);
          json.WriteStartArray("w");
          foreach (OcrWord word in line.Words)
          {
            json.WriteStartArray();
            json.WriteStringValue(word.Text);
            WriteBox(json, word.Box);
            json.WriteNumberValue(word.Confidence);
            json.WriteEndArray();
          }

          json.WriteEndArray();
          json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
      }

      return compressed.ToArray();
    }
  }

  /// <summary>Reads what <see cref="Serialize"/> wrote.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="stored"/> is null.</exception>
  /// <exception cref="FormatException">The bytes are not gzipped JSON of this shape.</exception>
  public static OcrPage Deserialize(byte[] stored)
  {
    ArgumentNullException.ThrowIfNull(stored);

    try
    {
      using (MemoryStream input = new(stored))
      using (GZipStream gzip = new(input, CompressionMode.Decompress))
      using (JsonDocument document = JsonDocument.Parse(gzip))
      {
        JsonElement root = document.RootElement;
        List<OcrLine> lines = [];
        foreach (JsonElement line in root.GetProperty("l").EnumerateArray())
        {
          List<OcrWord> words = [];
          foreach (JsonElement word in line.GetProperty("w").EnumerateArray())
          {
            words.Add(new OcrWord(word[0].GetString() ?? string.Empty, ReadBox(word, 1), word[5].GetInt32()));
          }

          lines.Add(new OcrLine(
            ReadBox(line.GetProperty("b"), 0),
            line.GetProperty("s").GetDouble(),
            line.GetProperty("o").GetDouble(),
            line.GetProperty("x").GetDouble(),
            line.GetProperty("a").GetInt32(),
            words));
        }

        double skew = root.TryGetProperty("k", out JsonElement k) ? k.GetDouble() : 0;
        return new OcrPage(root.GetProperty("w").GetInt32(), root.GetProperty("h").GetInt32(), lines, skew);
      }
    }
    catch (Exception ex) when (ex is JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
    {
      throw new FormatException("The stored OCR words are not readable.", ex);
    }
  }

  private static void WriteBox(Utf8JsonWriter json, OcrBox box)
  {
    json.WriteNumberValue(box.Left);
    json.WriteNumberValue(box.Top);
    json.WriteNumberValue(box.Right);
    json.WriteNumberValue(box.Bottom);
  }

  private static OcrBox ReadBox(JsonElement array, int start) =>
    new(array[start].GetInt32(), array[start + 1].GetInt32(), array[start + 2].GetInt32(), array[start + 3].GetInt32());
}