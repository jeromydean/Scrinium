using System.Globalization;

namespace Scrinium.SearchBenchmark.Data;

/// <summary>
/// The production properties of a bundle (POC-6): document type, tags, uploader and upload time. Each depends
/// only on the seed and the bundle's number, so it is the same on every sheet of the bundle and can be rebuilt
/// alone. Types, tags and uploaders are drawn by Zipf (a few common, many rare); uploads spread over the
/// <see cref="UploadYears"/> years before <see cref="UploadsEndAt"/>, recent ones more common.
/// </summary>
public sealed class BenchProperties
{
  /// <summary>
  /// The end of the upload period: fixed, so a seed always gives the same data. The facet queries use its day as
  /// "today", so their last-30-days histogram covers the newest uploads whenever the benchmark runs.
  /// </summary>
  public static readonly DateTimeOffset UploadsEndAt = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

  /// <summary>How many years of uploads the data spans.</summary>
  public const int UploadYears = 3;

  /// <summary>The share of bundles without a document type.</summary>
  public const double UntypedShare = 0.10;

  /// <summary>The most tags a bundle has (from 0).</summary>
  public const int MaxTagsPerBundle = 3;

  private const long TypeSalt = 1;
  private const long TagCountSalt = 2;
  private const long TagSalt = 3;
  private const long UploaderSalt = 4;
  private const long UploadSalt = 5;
  private const int TagDrawAttempts = 16;

  private readonly int _seed;
  private readonly double[] _typeCumulative;
  private readonly double[] _tagCumulative;
  private readonly double[] _uploaderCumulative;

  /// <summary>Creates the properties for <paramref name="shape"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="shape"/> is null.</exception>
  public BenchProperties(DataShape shape)
  {
    ArgumentNullException.ThrowIfNull(shape);
    _seed = shape.Seed;
    _typeCumulative = ZipfCumulative(shape.DocumentTypes);
    _tagCumulative = ZipfCumulative(shape.Tags);
    _uploaderCumulative = ZipfCumulative(shape.Uploaders);
  }

  /// <summary>The id of document type number <paramref name="index"/>.</summary>
  public string DocumentTypeId(int index) => Id(StableHash.Purpose.DocumentType, index);

  /// <summary>The id of tag number <paramref name="index"/>.</summary>
  public string TagId(int index) => Id(StableHash.Purpose.Tag, index);

  /// <summary>The principal id of uploader number <paramref name="index"/>.</summary>
  public string UploaderId(int index) => Id(StableHash.Purpose.Uploader, index);

  /// <summary>The bundle's document type id, or <c>null</c> for no type.</summary>
  public string? DocumentTypeOf(BenchBundle bundle)
  {
    ArgumentNullException.ThrowIfNull(bundle);
    double draw = Draw(bundle.Index, TypeSalt);
    if (draw < UntypedShare)
    {
      return null;
    }

    // The rest of the draw, stretched back to 0..1, picks the type.
    return DocumentTypeId(Pick(_typeCumulative, (draw - UntypedShare) / (1 - UntypedShare)));
  }

  /// <summary>The bundle's tag ids: 0 to <see cref="MaxTagsPerBundle"/>, distinct.</summary>
  public string[] TagsOf(BenchBundle bundle)
  {
    ArgumentNullException.ThrowIfNull(bundle);
    int count = Math.Min((int)(Draw(bundle.Index, TagCountSalt) * (MaxTagsPerBundle + 1)), _tagCumulative.Length);
    List<int> picked = new(count);
    for (int attempt = 0; picked.Count < count && attempt < TagDrawAttempts; attempt++)
    {
      int tag = Pick(_tagCumulative, Draw(bundle.Index, TagSalt + (attempt * 16)));
      if (!picked.Contains(tag))
      {
        picked.Add(tag);
      }
    }

    return picked.Select(TagId).ToArray();
  }

  /// <summary>The principal id of the bundle's uploader.</summary>
  public string UploaderOf(BenchBundle bundle)
  {
    ArgumentNullException.ThrowIfNull(bundle);
    return UploaderId(Pick(_uploaderCumulative, Draw(bundle.Index, UploaderSalt)));
  }

  /// <summary>
  /// When the bundle was uploaded: up to <see cref="UploadYears"/> years before <see cref="UploadsEndAt"/>. The age is
  /// the period times the square of a uniform draw, so the newest uploads are the most common.
  /// </summary>
  public DateTimeOffset UploadedAtOf(BenchBundle bundle)
  {
    ArgumentNullException.ThrowIfNull(bundle);
    double draw = Draw(bundle.Index, UploadSalt);
    TimeSpan period = UploadsEndAt - UploadsEndAt.AddYears(-UploadYears);
    long ageMs = (long)(period.TotalMilliseconds * draw * draw);
    return UploadsEndAt.AddMilliseconds(-ageMs - 1);
  }

  private string Id(StableHash.Purpose purpose, int index)
  {
    string hex = StableHash.Hex(_seed, purpose, index);
    return Guid.ParseExact(hex, "N").ToString("D", CultureInfo.InvariantCulture);
  }

  // A uniform draw from 0 (inclusive) to 1 (exclusive), from the bundle and a salt.
  private double Draw(long bundleIndex, long salt) =>
    (StableHash.Of(_seed, StableHash.Purpose.Property, bundleIndex, salt) >> 11) * (1.0 / (1UL << 53));

  private static int Pick(double[] cumulative, double draw)
  {
    int found = Array.BinarySearch(cumulative, draw);
    return Math.Min(found >= 0 ? found + 1 : ~found, cumulative.Length - 1);
  }

  // Value i gets weight 1/(i+1).
  private static double[] ZipfCumulative(int count)
  {
    double[] cumulative = new double[count];
    double total = 0;
    for (int i = 0; i < count; i++)
    {
      total += 1.0 / (i + 1);
      cumulative[i] = total;
    }

    for (int i = 0; i < count; i++)
    {
      cumulative[i] /= total;
    }

    cumulative[count - 1] = 1.0;
    return cumulative;
  }
}