namespace Scrinium.Client.ViewModels;

/// <summary>
/// Something that shows a sheet's thumbnail and gets it from <see cref="ResultThumbnailLoader"/>: a
/// result row (<see cref="SearchResultItem"/>) or an entry of a document's page strip (<see cref="ThumbnailItem"/>).
/// </summary>
public interface IThumbnailTarget
{
  /// <summary>The sheet whose thumbnail is shown.</summary>
  Guid SheetId { get; }

  /// <summary>The thumbnail's image bytes; <c>null</c> while off screen, loading, or when loading failed.</summary>
  byte[]? Image { get; }

  /// <summary><c>true</c> when the thumbnail could not be loaded.</summary>
  bool HasFailed { get; }

  /// <summary>Sets <see cref="Image"/>; <c>null</c> lets go of it.</summary>
  internal void SetImage(byte[]? image);

  /// <summary>Sets <see cref="HasFailed"/>.</summary>
  internal void MarkFailed();
}