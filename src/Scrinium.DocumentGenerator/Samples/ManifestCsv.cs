using System.Globalization;
using System.Text;

namespace Scrinium.DocumentGenerator.Samples;

/// <summary>
/// Writes and reads an export's <c>manifest.csv</c> (RFC 4180): a header line, then one <see cref="ManifestRow"/> per
/// line. A value holding a comma, a quote or a line break is quoted, with quotes doubled.
/// </summary>
public static class ManifestCsv
{
  /// <summary>The column names, in order.</summary>
  public static IReadOnlyList<string> Columns { get; } =
  [
    "number", "path", "original_file_name", "format", "content_type", "bytes", "sha256", "pages", "scanned", "kind",
    "industry", "group", "group_position", "uploader", "title", "author", "created", "patient_id",
    "barcode_type", "barcode_value", "barcode_page",
  ];

  private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

  /// <summary>The header line, with its line break.</summary>
  public static string Header => Line(Columns);

  /// <summary>The line of <paramref name="row"/>, with its line break.</summary>
  public static string Row(ManifestRow row)
  {
    ArgumentNullException.ThrowIfNull(row);
    return Line(
    [
      row.Number.ToString(Invariant), row.Path, row.OriginalFileName, row.Format, row.ContentType, row.Bytes.ToString(Invariant),
      row.Sha256, row.Pages.ToString(Invariant), row.Scanned ? "true" : "false", row.Kind, row.Industry, row.Group.ToString(Invariant),
      row.GroupPosition.ToString(Invariant), row.Uploader, row.Title, row.Author, row.Created, row.PatientId,
      row.BarcodeType, row.BarcodeValue, row.BarcodePage,
    ]);
  }

  /// <summary>
  /// Reads the rows of a manifest. A record that doesn't parse (such as a last line cut off by an interrupted run) is
  /// skipped, and so is the header.
  /// </summary>
  public static IReadOnlyList<ManifestRow> Parse(string text)
  {
    ArgumentNullException.ThrowIfNull(text);
    List<ManifestRow> rows = [];
    foreach (List<string> record in Records(text))
    {
      if (record.Count == Columns.Count && TryRow(record, out ManifestRow? row))
      {
        rows.Add(row);
      }
    }

    return rows;
  }

  /// <summary>Splits CSV text into records of fields, undoing the quoting. A record cut off inside quotes is dropped.</summary>
  public static IEnumerable<List<string>> Records(string text)
  {
    ArgumentNullException.ThrowIfNull(text);
    List<string> record = [];
    StringBuilder field = new();
    bool quoted = false;
    bool any = false;
    for (int i = 0; i < text.Length; i++)
    {
      char c = text[i];
      if (quoted)
      {
        if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
        {
          field.Append('"');
          i++;
        }
        else if (c == '"')
        {
          quoted = false;
        }
        else
        {
          field.Append(c);
        }

        continue;
      }

      switch (c)
      {
        case '"':
          quoted = true;
          any = true;
          break;
        case ',':
          record.Add(field.ToString());
          field.Clear();
          any = true;
          break;
        case '\r':
          break;
        case '\n':
          record.Add(field.ToString());
          field.Clear();
          yield return record;
          record = [];
          any = false;
          break;
        default:
          field.Append(c);
          any = true;
          break;
      }
    }

    if (any && !quoted)
    {
      record.Add(field.ToString());
      yield return record;
    }
  }

  private static bool TryRow(List<string> f, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ManifestRow? row)
  {
    row = null;
    if (!int.TryParse(f[0], NumberStyles.None, Invariant, out int number)
      || !long.TryParse(f[5], NumberStyles.None, Invariant, out long bytes)
      || !int.TryParse(f[7], NumberStyles.None, Invariant, out int pages)
      || !bool.TryParse(f[8], out bool scanned)
      || !int.TryParse(f[11], NumberStyles.None, Invariant, out int group)
      || !int.TryParse(f[12], NumberStyles.None, Invariant, out int position))
    {
      return false;
    }

    row = new ManifestRow(number, f[1], f[2], f[3], f[4], bytes, f[6], pages, scanned, f[9], f[10], group, position, f[13], f[14], f[15], f[16], f[17], f[18], f[19], f[20]);
    return true;
  }

  private static string Line(IEnumerable<string> values)
  {
    StringBuilder line = new();
    bool first = true;
    foreach (string value in values)
    {
      if (!first)
      {
        line.Append(',');
      }

      first = false;
      if (value.AsSpan().IndexOfAny(",\"\r\n") >= 0)
      {
        line.Append('"').Append(value.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
      }
      else
      {
        line.Append(value);
      }
    }

    return line.Append("\r\n").ToString();
  }
}