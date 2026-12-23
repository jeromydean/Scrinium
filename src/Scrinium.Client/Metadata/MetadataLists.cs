using Scrinium.Client.Api;

namespace Scrinium.Client.Metadata;

/// <summary>
/// The client's copy of the tag and document type lists (POC-5), archived entries included. Loaded at sign-in
/// (<see cref="LoadAsync"/>) and refreshed with <c>If-None-Match</c> when a picker or the filter panel opens, at
/// most once per <see cref="RefreshInterval"/> (<see cref="RefreshAsync"/>). One copy is shared by the app.
/// </summary>
public sealed class MetadataLists
{
  /// <summary>The shortest time between two refreshes that <see cref="RefreshAsync"/> makes.</summary>
  public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1);

  private readonly IScriniumApiClient _apiClient;
  private readonly TimeProvider _timeProvider;
  private string? _tagsETag;
  private string? _typesETag;
  private DateTimeOffset? _loadedAt;

  /// <summary>Creates an empty copy.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public MetadataLists(IScriniumApiClient apiClient, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(apiClient);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _apiClient = apiClient;
    _timeProvider = timeProvider;
  }

  /// <summary>Raised after a load changed <see cref="Tags"/> or <see cref="DocumentTypes"/>.</summary>
  public event EventHandler? Changed;

  /// <summary>Every tag, archived ones included, by name.</summary>
  public IReadOnlyList<TagSummary> Tags { get; private set; } = [];

  /// <summary>Every document type, archived ones included, by name.</summary>
  public IReadOnlyList<DocumentTypeSummary> DocumentTypes { get; private set; } = [];

  /// <summary>The active tags (not archived), by name.</summary>
  public IReadOnlyList<TagSummary> ActiveTags => Tags.Where(t => !t.Archived).ToList();

  /// <summary>The active document types (not archived), by name.</summary>
  public IReadOnlyList<DocumentTypeSummary> ActiveDocumentTypes => DocumentTypes.Where(t => !t.Archived).ToList();

  /// <summary>Returns the tag with this id, or <c>null</c>.</summary>
  public TagSummary? FindTag(Guid id) => Tags.FirstOrDefault(t => t.Id == id);

  /// <summary>Returns the document type with this id, or <c>null</c>.</summary>
  public DocumentTypeSummary? FindDocumentType(Guid id) => DocumentTypes.FirstOrDefault(t => t.Id == id);

  /// <summary>Asks the server for both lists now; a list the server says is unchanged is kept.</summary>
  /// <param name="ct">Cancels the requests.</param>
  /// <returns><c>false</c> when a list couldn't be loaded (the old copy is kept).</returns>
  public async Task<bool> LoadAsync(CancellationToken ct = default)
  {
    bool changed = false;
    try
    {
      MetadataList<TagSummary>? tags = await _apiClient.GetTagsAsync(_tagsETag, ct);
      if (tags is not null)
      {
        Tags = tags.Items.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        _tagsETag = tags.ETag;
        changed = true;
      }

      MetadataList<DocumentTypeSummary>? types = await _apiClient.GetDocumentTypesAsync(_typesETag, ct);
      if (types is not null)
      {
        DocumentTypes = types.Items.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        _typesETag = types.ETag;
        changed = true;
      }

      _loadedAt = _timeProvider.GetUtcNow();
      return true;
    }
    catch (ScriniumApiException)
    {
      return false;
    }
    finally
    {
      if (changed)
      {
        Changed?.Invoke(this, EventArgs.Empty);
      }
    }
  }

  /// <summary>Loads the lists when they were never loaded or the last load is <see cref="RefreshInterval"/> old.</summary>
  /// <param name="ct">Cancels the requests.</param>
  /// <returns><c>false</c> when a list couldn't be loaded.</returns>
  public Task<bool> RefreshAsync(CancellationToken ct = default) =>
    _loadedAt is DateTimeOffset loaded && _timeProvider.GetUtcNow() - loaded < RefreshInterval
      ? Task.FromResult(true)
      : LoadAsync(ct);

  /// <summary>Forgets both lists (sign-out); raises <see cref="Changed"/>.</summary>
  public void Clear()
  {
    Tags = [];
    DocumentTypes = [];
    _tagsETag = null;
    _typesETag = null;
    _loadedAt = null;
    Changed?.Invoke(this, EventArgs.Empty);
  }
}