using Scrinium.Client.Api;

namespace Scrinium.Client.Metadata;

/// <summary>
/// The client's copy of the tag, document type and status lists (POC-5, WORK-1), archived entries included. Loaded at sign-in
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
  private string? _statusesETag;
  private string? _accessTagsETag;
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

  /// <summary>Raised after a load changed one of the lists.</summary>
  public event EventHandler? Changed;

  /// <summary>Every tag, archived ones included, by name.</summary>
  public IReadOnlyList<TagSummary> Tags { get; private set; } = [];

  /// <summary>Every document type, archived ones included, by name.</summary>
  public IReadOnlyList<DocumentTypeSummary> DocumentTypes { get; private set; } = [];

  /// <summary>Every document status (WORK-1), archived ones included, by category and then name.</summary>
  public IReadOnlyList<StatusSummary> Statuses { get; private set; } = [];

  /// <summary>Returns the status with this id, or <c>null</c>.</summary>
  public StatusSummary? FindStatus(Guid id) => Statuses.FirstOrDefault(s => s.Id == id);

  /// <summary>
  /// Returns the statuses a document of this type can be given (WORK-1), in the type's order: its active ones. Empty without
  /// a type or for a type without statuses.
  /// </summary>
  public IReadOnlyList<StatusSummary> StatusesOf(Guid? documentTypeId) =>
    documentTypeId is Guid id && FindDocumentType(id)?.StatusIds is { } statusIds
      ? [.. statusIds.Select(FindStatus).OfType<StatusSummary>().Where(s => !s.Archived)]
      : [];

  /// <summary>
  /// Returns the status a document has after its type changed (WORK-1), as the server decides it: its status when the new type
  /// uses it too, else the type's first active one, else none.
  /// </summary>
  /// <param name="documentTypeId">The new type, or <c>null</c>.</param>
  /// <param name="statusId">The status it had, or <c>null</c>.</param>
  public StatusSummary? StatusAfterTypeChange(Guid? documentTypeId, Guid? statusId)
  {
    if (statusId is Guid kept && documentTypeId is Guid type && FindDocumentType(type)?.StatusIds?.Contains(kept) == true)
    {
      return FindStatus(kept);
    }

    IReadOnlyList<StatusSummary> statuses = StatusesOf(documentTypeId);
    return statuses.Count > 0 ? statuses[0] : null;
  }

  /// <summary>
  /// The active Access tags with their grants and the user's delegation (POC-5b), by name; empty until loaded or
  /// when the list couldn't be read.
  /// </summary>
  public IReadOnlyList<AccessTagSummary> AccessTags { get; private set; } = [];

  /// <summary>Whether an Access tag is routed to the user: their groups may remove it ("Routed to me").</summary>
  public bool HasRoutedTags => AccessTags.Any(t => t.MayRemove);

  /// <summary>Returns the Access tag with this id, or <c>null</c> (archived ones aren't listed).</summary>
  public AccessTagSummary? FindAccessTag(Guid id) => AccessTags.FirstOrDefault(t => t.Id == id);

  /// <summary>Returns the shield's tooltip for a tag (<see cref="AccessTagText.Tip"/>), its grants when known.</summary>
  public string AccessTip(Guid id) => AccessTagText.Tip(FindAccessTag(id)?.Grants);

  /// <summary>The active tags (not archived), by name.</summary>
  public IReadOnlyList<TagSummary> ActiveTags => Tags.Where(t => !t.Archived).ToList();

  /// <summary>The active document types (not archived), by name.</summary>
  public IReadOnlyList<DocumentTypeSummary> ActiveDocumentTypes => DocumentTypes.Where(t => !t.Archived).ToList();

  /// <summary>Returns the tag with this id, or <c>null</c>.</summary>
  public TagSummary? FindTag(Guid id) => Tags.FirstOrDefault(t => t.Id == id);

  /// <summary>Returns the document type with this id, or <c>null</c>.</summary>
  public DocumentTypeSummary? FindDocumentType(Guid id) => DocumentTypes.FirstOrDefault(t => t.Id == id);

  /// <summary>Asks the server for the lists now; a list the server says is unchanged is kept.</summary>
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

      MetadataList<StatusSummary>? statuses = await _apiClient.GetStatusesAsync(_statusesETag, ct);
      if (statuses is not null)
      {
        Statuses = [.. statuses.Items.OrderBy(s => StatusCategories.Order(s.Category)).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)];
        _statusesETag = statuses.ETag;
        changed = true;
      }

      MetadataList<AccessTagSummary>? accessTags = await _apiClient.GetAccessTagsAsync(_accessTagsETag, ct);
      if (accessTags is not null)
      {
        AccessTags = accessTags.Items.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        _accessTagsETag = accessTags.ETag;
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

  /// <summary>Forgets the lists (sign-out); raises <see cref="Changed"/>.</summary>
  public void Clear()
  {
    Tags = [];
    DocumentTypes = [];
    Statuses = [];
    AccessTags = [];
    _accessTagsETag = null;
    _statusesETag = null;
    _tagsETag = null;
    _typesETag = null;
    _loadedAt = null;
    Changed?.Invoke(this, EventArgs.Empty);
  }
}