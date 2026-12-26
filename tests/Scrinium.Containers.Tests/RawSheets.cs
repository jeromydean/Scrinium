using System.Globalization;
using System.Text;
using System.Text.Json;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Containers.Tests;

/// <summary>
/// Writes sheet documents straight to a test index with <c>refresh=true</c>, so facet and day-filter tests (POC-6)
/// control each bundle's type, tags, uploader and upload time exactly. Each bundle also gets its entry (SEARCH-24), as the indexer writes it. Only the fields search and facets read.
/// </summary>
public static class RawSheets
{
  /// <summary>Writes every sheet of <paramref name="bundles"/> and refreshes the index.</summary>
  public static async Task WriteAsync(HttpClient client, string index, IEnumerable<RawBundle> bundles, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(client);
    ArgumentException.ThrowIfNullOrWhiteSpace(index);
    ArgumentNullException.ThrowIfNull(bundles);

    StringBuilder body = new();
    foreach (IGrouping<Guid, RawBundle> uploads in bundles.GroupBy(b => b.Id))
    {
      AppendBundle(body, uploads.Key, [.. uploads]);
    }

    using (StringContent content = new(body.ToString(), Encoding.UTF8, "application/x-ndjson"))
    using (HttpResponseMessage response = await client.PostAsync(Uri.EscapeDataString(index) + "/_bulk?refresh=true", content, ct))
    {
      response.EnsureSuccessStatusCode();
      OpenSearchBulk.ThrowIfAnyItemFailed(await response.Content.ReadAsStringAsync(ct));
    }
  }

  // The sheets of every upload into one bundle, numbered through, and the bundle's entry with each distinct value.
  private static void AppendBundle(StringBuilder body, Guid id, List<RawBundle> uploads)
  {
    string bundleId = id.ToString("D");
    List<string> texts = [];
    string? firstSheet = null;
    foreach (RawBundle bundle in uploads)
    {
      for (int page = 0; page < bundle.Pages; page++)
      {
        Guid sheetId = Guid.CreateVersion7();
        Dictionary<string, object> source = new()
        {
          [OpenSearchFields.EntryKindField] = OpenSearchFields.EntryKindSheet,
          [OpenSearchFields.SheetIdField] = sheetId.ToString("D"),
          [OpenSearchFields.BundleIdField] = bundleId,
          [OpenSearchFields.PositionField] = (texts.Count + 1L) * 1024,
          [OpenSearchFields.AccessTokensField] = new[] { bundle.Token },
          [OpenSearchFields.ContentTypeField] = bundle.ContentType,
          [OpenSearchFields.UploadedByField] = bundle.Uploader,
          [OpenSearchFields.UploadedAtField] = OpenSearchSheetDocument.FormatDate(bundle.UploadedAt),
          [OpenSearchFields.PageTextField] = "page " + (texts.Count + 1),
          [OpenSearchFields.FileMetaField] = bundle.FileMeta,
        };
        texts.Add("page " + (texts.Count + 1));
        firstSheet ??= sheetId.ToString("D");
        AddProperties(source, bundle);
        Append(body, OpenSearchDocumentIds.ForSheet(new Identity(id), new Identity(sheetId)), bundleId, source);
      }
    }

    Dictionary<string, object> entry = new()
    {
      [OpenSearchFields.EntryKindField] = OpenSearchFields.EntryKindBundle,
      [OpenSearchFields.SheetIdField] = firstSheet ?? throw new ArgumentException("A bundle needs a page.", nameof(uploads)),
      [OpenSearchFields.BundleIdField] = bundleId,
      [OpenSearchFields.PositionField] = 1024L,
      [OpenSearchFields.AccessTokensField] = new[] { uploads[0].Token },
      [OpenSearchFields.ContentTypeField] = uploads.Select(u => u.ContentType).Distinct().ToArray(),
      [OpenSearchFields.UploadedByField] = uploads.Select(u => u.Uploader).Distinct().ToArray(),
      [OpenSearchFields.UploadedAtField] = uploads.Select(u => OpenSearchSheetDocument.FormatDate(u.UploadedAt)).Distinct().ToArray(),
      [OpenSearchFields.PageCountField] = texts.Count,
      [OpenSearchFields.FileMetaField] = uploads.SelectMany(u => u.FileMeta).Distinct().ToArray(),
      [OpenSearchFields.BundleTextField] = texts,
    };
    AddProperties(entry, uploads[0]);
    Append(body, OpenSearchDocumentIds.ForBundle(new Identity(id)), bundleId, entry);
  }

  private static void AddProperties(Dictionary<string, object> source, RawBundle bundle)
  {
    if (bundle.DocumentType is string type)
    {
      source[OpenSearchFields.DocumentTypeField] = type;
    }

    if (bundle.Tags.Count > 0)
    {
      source[OpenSearchFields.TagsField] = bundle.Tags;
    }

    foreach ((string field, string? value) in new[]
    {
      (OpenSearchFields.StatusField, bundle.Status),
      (OpenSearchFields.AssignedToField, bundle.AssignedTo),
      (OpenSearchFields.DocumentDateField, DayText(bundle.DocumentDate)),
      (OpenSearchFields.DueDateField, DayText(bundle.DueDate)),
      (OpenSearchFields.ExpiresDateField, DayText(bundle.ExpiresDate)),
    })
    {
      if (value is not null)
      {
        source[field] = value;
      }
    }
  }

  private static string? DayText(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

  private static void Append(StringBuilder body, string id, string bundleId, Dictionary<string, object> source)
  {
    body.Append(JsonSerializer.Serialize(new { index = new Dictionary<string, string> { ["_id"] = id, ["routing"] = bundleId } })).Append('\n');
    body.Append(JsonSerializer.Serialize(source)).Append('\n');
  }
}