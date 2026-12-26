using System.Text;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.OpenSearch;
using Scrinium.SearchBenchmark.Indexing;

namespace Scrinium.SearchBenchmark.Data;

/// <summary>
/// Builds the index documents of a <see cref="BenchWorld"/>: sheets with the production fields plus every
/// variant's fields, bundle documents (variant A) and container documents (variant D). A sheet depends
/// only on the seed and its own number, so any bundle's sheets can be rebuilt alone.
/// </summary>
public sealed class BenchDocuments
{
  private static readonly (string Extension, string ContentType, double Share)[] FileTypes =
  [
    ("pdf", "application/pdf", 0.60),
    ("tif", "image/tiff", 0.20),
    ("docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", 0.10),
    ("png", "image/png", 0.05),
    ("jpg", "image/jpeg", 0.05),
  ];

  private const int PositionGap = 1024;

  // The fields only the ACL variants need; production doesn't index them.
  private static readonly string[] AclOnlyFields =
  [
    BenchFields.DocType,
    BenchFields.ContainerId,
    BenchFields.SheetTokens,
    BenchFields.Override,
    BenchFields.OverrideTokens,
  ];

  // The sheet fields whose distinct values a bundle entry collects.
  private static readonly string[] CollectedFields =
  [
    OpenSearchFields.UploadedAtField,
    OpenSearchFields.UploadedByField,
    OpenSearchFields.FileNameField,
    OpenSearchFields.FileExtField,
    OpenSearchFields.ContentTypeField,
    OpenSearchFields.FileSizeField,
  ];

  // The bundle's own fields, the same on each of its sheets.
  private static readonly string[] BundleFields =
  [
    OpenSearchFields.BundleIdField,
    OpenSearchFields.DocNumberField,
    OpenSearchFields.DocumentTypeField,
    OpenSearchFields.TagsField,
    OpenSearchFields.AccessTokensField,
  ];

  private readonly BenchWorld _world;
  private readonly BenchProperties _properties;

  /// <summary>Creates the builder for <paramref name="world"/>.</summary>
  public BenchDocuments(BenchWorld world)
  {
    ArgumentNullException.ThrowIfNull(world);
    _world = world;
    _properties = new BenchProperties(world.Shape);
  }

  /// <summary>The file extension of a bundle's original file.</summary>
  public string FileExtension(BenchBundle bundle) => FileType(bundle).Extension;

  /// <summary>The sheet documents of <paramref name="bundle"/>, in position order.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is null.</exception>
  public IEnumerable<Dictionary<string, object>> SheetsOf(BenchBundle bundle)
  {
    ArgumentNullException.ThrowIfNull(bundle);
    return SheetsIterator(bundle);
  }

  /// <summary>
  /// The documents of <paramref name="bundle"/> in an index with <paramref name="layout"/>: the bundle's own document,
  /// if the layout has one, then its sheets.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="layout"/> is unknown.</exception>
  public IReadOnlyList<Dictionary<string, object>> DocumentsOf(BenchBundle bundle, IndexLayout layout)
  {
    ArgumentNullException.ThrowIfNull(bundle);
    switch (layout)
    {
      case IndexLayout.Acl:
        return [BundleDocument(bundle), .. SheetsOf(bundle)];
      case IndexLayout.SheetsOnly:
        return ProductionSheets(bundle);
      case IndexLayout.BundleEntries:
        List<Dictionary<string, object>> sheets = ProductionSheets(bundle);
        Dictionary<string, object> entry = EntryFrom(bundle, sheets);
        foreach (Dictionary<string, object> sheet in sheets)
        {
          sheet.Remove(BenchFields.BundleAnchor);
          sheet.Add(BenchFields.DocType, BenchFields.SheetDocType);
        }

        return [entry, .. sheets];
      default:
        throw new ArgumentOutOfRangeException(nameof(layout), layout, "Unknown index layout.");
    }
  }

  /// <summary>
  /// SEARCH-24's entry of <paramref name="bundle"/>: the bundle's fields, every distinct value of its sheets' fields,
  /// the text of all pages (one value per page) and the id and position of its first sheet.
  /// </summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is null.</exception>
  public Dictionary<string, object> BundleEntry(BenchBundle bundle)
  {
    ArgumentNullException.ThrowIfNull(bundle);
    return EntryFrom(bundle, ProductionSheets(bundle));
  }

  /// <summary>The text of page <paramref name="page"/> (from 0) of <paramref name="bundle"/>, planted words included.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is null.</exception>
  public string PageTextOf(BenchBundle bundle, int page)
  {
    ArgumentNullException.ThrowIfNull(bundle);
    return PlantedPairs.AddTo(PageText(bundle.FirstSheet + page), PlantedPairs.For(_world.Shape, bundle), page);
  }

  private List<Dictionary<string, object>> ProductionSheets(BenchBundle bundle)
  {
    List<Dictionary<string, object>> sheets = [];
    foreach (Dictionary<string, object> sheet in SheetsIterator(bundle))
    {
      sheet.Add(OpenSearchFields.AccessTokensField, sheet[BenchFields.SheetTokens]);
      foreach (string field in AclOnlyFields)
      {
        sheet.Remove(field);
      }

      sheets.Add(sheet);
    }

    return sheets;
  }

  private static Dictionary<string, object> EntryFrom(BenchBundle bundle, List<Dictionary<string, object>> sheets)
  {
    Dictionary<string, object> first = sheets[0];
    Dictionary<string, object> entry = new()
    {
      { OpenSearchFields.IdField, bundle.Id.ToString("D") + "!bundle" },
      { BenchFields.DocType, BenchFields.BundleDocType },
      { OpenSearchFields.SheetIdField, first[OpenSearchFields.SheetIdField] },
      { OpenSearchFields.PositionField, first[OpenSearchFields.PositionField] },
      { BenchFields.BundleText, sheets.Select(s => s[OpenSearchFields.PageTextField]).ToArray() },
    };

    foreach (string field in BundleFields)
    {
      if (first.TryGetValue(field, out object? value))
      {
        entry.Add(field, value);
      }
    }

    foreach (string field in CollectedFields)
    {
      object[] values = sheets.Select(s => s[field]).Distinct().ToArray();
      entry.Add(field, values.Length == 1 ? values[0] : values);
    }

    return entry;
  }

  private IEnumerable<Dictionary<string, object>> SheetsIterator(BenchBundle bundle)
  {
    int seed = _world.Shape.Seed;
    (string extension, string contentType, _) = FileType(bundle);
    long createdMs = (WorldGenerator.FirstBundleAt + (WorldGenerator.BundleSpacing * bundle.Index)).ToUnixTimeMilliseconds();
    string uploadedAt = OpenSearchSheetDocument.FormatDate(_properties.UploadedAtOf(bundle));
    string uploadedBy = _properties.UploaderOf(bundle);
    string? documentType = _properties.DocumentTypeOf(bundle);
    string[] tags = _properties.TagsOf(bundle);
    string sourceFileId = StableHash.Uuid7(seed, StableHash.Purpose.SourceFile, bundle.Index, 0, createdMs).ToString("D");
    string fileName = "Synthetic_Document_" + bundle.DocumentNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) + "." + extension;
    long fileSize = 20_000 + (long)(StableHash.Of(seed, StableHash.Purpose.SourceFile, bundle.Index, 3) % 2_000_000UL);
    string bundleId = bundle.Id.ToString("D");
    BenchContainer container = _world.Containers[bundle.ContainerIndex];
    string[] effective = _world.EffectiveTokens(bundle).ToArray();

    for (int i = 0; i < bundle.SheetCount; i++)
    {
      long sheetNumber = bundle.FirstSheet + i;
      Guid sheetId = StableHash.Uuid7(seed, StableHash.Purpose.Sheet, sheetNumber, 0, createdMs);
      Dictionary<string, object> document = new()
      {
        { OpenSearchFields.IdField, OpenSearchDocumentIds.ForSheet(new Identity(bundle.Id), new Identity(sheetId)) },
        { BenchFields.DocType, BenchFields.SheetDocType },
        { OpenSearchFields.SheetIdField, sheetId.ToString("D") },
        { OpenSearchFields.BundleIdField, bundleId },
        { OpenSearchFields.PositionField, (i + 1L) * PositionGap },
        { OpenSearchFields.DocNumberField, bundle.DocumentNumber },
        { OpenSearchFields.UploadedAtField, uploadedAt },
        { OpenSearchFields.UploadedByField, uploadedBy },
        { OpenSearchFields.SourceFileIdField, sourceFileId },
        { OpenSearchFields.SourceIndexField, i },
        { OpenSearchFields.FileNameField, fileName },
        { OpenSearchFields.FileExtField, extension },
        { OpenSearchFields.ContentTypeField, contentType },
        { OpenSearchFields.FileSizeField, fileSize },
        { OpenSearchFields.PageTextField, PageTextOf(bundle, i) },
        { BenchFields.ContainerId, container.Id },
        { BenchFields.SheetTokens, effective },
      };

      if (documentType is not null)
      {
        document.Add(OpenSearchFields.DocumentTypeField, documentType);
      }

      if (tags.Length > 0)
      {
        document.Add(OpenSearchFields.TagsField, tags);
      }

      // The bundle's first sheet is its anchor (POC-6 slice 4), as the attach stage set it before SEARCH-24.
      if (i == 0)
      {
        document.Add(BenchFields.BundleAnchor, true);
      }

      if (bundle.OverrideTokens is not null)
      {
        document.Add(BenchFields.Override, true);
        document.Add(BenchFields.OverrideTokens, bundle.OverrideTokens.ToArray());
      }

      yield return document;
    }
  }

  /// <summary>The bundle document (variant A's join target), with the bundle's effective tokens.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is null.</exception>
  public Dictionary<string, object> BundleDocument(BenchBundle bundle)
  {
    ArgumentNullException.ThrowIfNull(bundle);
    DateTimeOffset createdAt = WorldGenerator.FirstBundleAt + (WorldGenerator.BundleSpacing * bundle.Index);
    return new Dictionary<string, object>
    {
      { OpenSearchFields.IdField, bundle.Id.ToString("D") + "!bundle" },
      { BenchFields.DocType, BenchFields.BundleDocType },
      { OpenSearchFields.BundleIdField, bundle.Id.ToString("D") },
      { OpenSearchFields.DocNumberField, bundle.DocumentNumber },
      { BenchFields.CreatedAt, OpenSearchSheetDocument.FormatDate(createdAt) },
      { BenchFields.BundleAccessTokens, _world.EffectiveTokens(bundle).ToArray() },
    };
  }

  /// <summary>The container document (variant D's join target), with the container's tokens.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="container"/> is null.</exception>
  public static Dictionary<string, object> ContainerDocument(BenchContainer container)
  {
    ArgumentNullException.ThrowIfNull(container);
    return new Dictionary<string, object>
    {
      { OpenSearchFields.IdField, "container!" + container.Id },
      { BenchFields.DocType, BenchFields.ContainerDocType },
      { BenchFields.ContainerId, container.Id },
      { BenchFields.ContainerTokens, container.Tokens.ToArray() },
    };
  }

  /// <summary>The page text of sheet number <paramref name="sheetNumber"/>: Zipf-drawn words, from half to one and a half times <see cref="DataShape.WordsPerPage"/>.</summary>
  public string PageText(long sheetNumber)
  {
    Random random = new(StableHash.SeedFor(_world.Shape.Seed, StableHash.Purpose.Text, sheetNumber));
    int perPage = _world.Shape.WordsPerPage;
    int count = random.Next(perPage / 2, (perPage * 3 / 2) + 1);
    StringBuilder text = new(count * 5);
    for (int w = 0; w < count; w++)
    {
      if (w > 0)
      {
        text.Append(' ');
      }

      text.Append(_world.Vocabulary.Words[_world.Vocabulary.SampleRank(random)]);
    }

    return text.ToString();
  }

  private (string Extension, string ContentType, double Share) FileType(BenchBundle bundle)
  {
    double draw = (StableHash.Of(_world.Shape.Seed, StableHash.Purpose.SourceFile, bundle.Index, 5) >> 11) * (1.0 / (1UL << 53));
    double running = 0;
    foreach ((string Extension, string ContentType, double Share) type in FileTypes)
    {
      running += type.Share;
      if (draw < running)
      {
        return type;
      }
    }

    return FileTypes[^1];
  }
}