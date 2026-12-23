using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>Settings → Document types (POC-5 slice 6): a Records manager keeps the list of document types.</summary>
public sealed class DocumentTypeListViewModel : MetadataListPageViewModel
{
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public DocumentTypeListViewModel(IScriniumApiClient apiClient, MetadataLists lists, TimeProvider timeProvider)
    : base(apiClient, lists, timeProvider)
  {
  }

  /// <inheritdoc />
  public override MetadataListKind Kind => MetadataListKind.DocumentTypes;

  /// <inheritdoc />
  public override string Noun => "document type";
}