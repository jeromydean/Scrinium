using Scrinium.Core.Models;

namespace Scrinium.Infrastructure.Search.Solr;

/// <summary>
/// Maps a bundle to its Solr document: its id, document number, creation time and ACL tokens. The
/// search joins every sheet to its bundle document to filter by access, so an ACL change re-indexes
/// only this one document.
/// </summary>
public static class SolrBundleDocument
{
  /// <summary><c>doc_type</c> value for bundles.</summary>
  public const string BundleDocType = "bundle";

  /// <summary>Builds the field dictionary for <paramref name="bundle"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is null.</exception>
  public static Dictionary<string, object> From(Bundle bundle)
  {
    ArgumentNullException.ThrowIfNull(bundle);

    return new Dictionary<string, object>
    {
      { SolrQuery.IdField, SolrDocumentIds.ForBundle(bundle.Id) },
      { SolrQuery.DocTypeField, BundleDocType },
      { SolrQuery.BundleIdField, bundle.Id.Value.ToString() },
      { SolrQuery.DocNumberField, bundle.DocumentNumber },
      { SolrQuery.CreatedAtField, SolrSheetDocument.FormatDate(bundle.CreatedAt) },
      { SolrQuery.AccessTokensField, bundle.AllowedAccessTokens.ToArray() },
    };
  }
}