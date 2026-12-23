namespace Scrinium.Client.Api;

/// <summary>Which managed list a Settings page keeps (POC-5).</summary>
public enum MetadataListKind
{
  /// <summary>The tags (<c>/api/admin/tags</c>).</summary>
  Tags,

  /// <summary>The document types (<c>/api/admin/document-types</c>).</summary>
  DocumentTypes,
}