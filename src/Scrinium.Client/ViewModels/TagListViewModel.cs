using Scrinium.Client.Api;
using Scrinium.Client.Metadata;

namespace Scrinium.Client.ViewModels;

/// <summary>Settings → Tags (POC-5 slice 6): a Records manager renames, recolours, archives, restores and deletes tags.</summary>
public sealed class TagListViewModel : MetadataListPageViewModel
{
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public TagListViewModel(IScriniumApiClient apiClient, MetadataLists lists, TimeProvider timeProvider)
    : base(apiClient, lists, timeProvider)
  {
  }

  /// <inheritdoc />
  public override MetadataListKind Kind => MetadataListKind.Tags;

  /// <inheritdoc />
  public override string Noun => "tag";
}