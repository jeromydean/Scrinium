using System.Text;
using System.Text.Json;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Search.OpenSearch;

namespace Scrinium.Containers.Tests;

/// <summary>
/// Writes sheet documents straight to a test index with <c>refresh=true</c>, so facet and day-filter tests (POC-6)
/// control each bundle's type, tags, uploader and upload time exactly. Each bundle's first sheet is its anchor, as the indexer writes it. Only the fields search and facets read.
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
    foreach (RawBundle bundle in bundles)
    {
      string bundleId = bundle.Id.ToString("D");
      for (int page = 0; page < bundle.Pages; page++)
      {
        Guid sheetId = Guid.CreateVersion7();
        Dictionary<string, object> source = new()
        {
          [OpenSearchFields.SheetIdField] = sheetId.ToString("D"),
          [OpenSearchFields.BundleIdField] = bundleId,
          [OpenSearchFields.PositionField] = (page + 1L) * 1024,
          [OpenSearchFields.AccessTokensField] = new[] { bundle.Token },
          [OpenSearchFields.ContentTypeField] = bundle.ContentType,
          [OpenSearchFields.UploadedByField] = bundle.Uploader,
          [OpenSearchFields.UploadedAtField] = OpenSearchSheetDocument.FormatDate(bundle.UploadedAt),
          [OpenSearchFields.PageTextField] = "page " + (page + 1),
        };
        if (page == 0 && bundle.Anchored)
        {
          source[OpenSearchFields.BundleAnchorField] = true;
        }

        if (bundle.DocumentType is string type)
        {
          source[OpenSearchFields.DocumentTypeField] = type;
        }

        if (bundle.Tags.Count > 0)
        {
          source[OpenSearchFields.TagsField] = bundle.Tags;
        }

        string id = OpenSearchDocumentIds.ForSheet(new Identity(bundle.Id), new Identity(sheetId));
        body.Append(JsonSerializer.Serialize(new { index = new Dictionary<string, string> { ["_id"] = id, ["routing"] = bundleId } })).Append('\n');
        body.Append(JsonSerializer.Serialize(source)).Append('\n');
      }
    }

    using (StringContent content = new(body.ToString(), Encoding.UTF8, "application/x-ndjson"))
    using (HttpResponseMessage response = await client.PostAsync(Uri.EscapeDataString(index) + "/_bulk?refresh=true", content, ct))
    {
      response.EnsureSuccessStatusCode();
      OpenSearchBulk.ThrowIfAnyItemFailed(await response.Content.ReadAsStringAsync(ct));
    }
  }
}