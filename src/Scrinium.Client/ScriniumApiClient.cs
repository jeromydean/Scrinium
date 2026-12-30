using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Scrinium.Client.Api;
using Scrinium.Client.Api.Health;

namespace Scrinium.Client;

/// <summary>
/// <see cref="IScriniumApiClient"/> over HTTP. The <see cref="HttpClient.BaseAddress"/> must be the
/// API's address ending with <c>/</c> (use <see cref="BaseAddress.Create"/>).
/// </summary>
/// <remarks>
/// The <see cref="HttpClient.Timeout"/> bounds uploads (<see cref="ClientServiceCollectionExtensions.UploadTimeout"/>);
/// every other call is also cut off after <see cref="ClientServiceCollectionExtensions.ApiTimeout"/>.
/// </remarks>
public sealed class ScriniumApiClient : IScriniumApiClient
{
  // The API has no anonymous endpoint; an unauthenticated search answers 401 when the API is up.
  private const string ProbePath = "api/search?limit=1";
  private const string SearchPath = "api/search";
  private const string SearchFacetsPath = "api/search/facets";
  private const string UploadPath = "api/documents/upload";
  private const string UploadStatusPath = "api/documents/uploads/";
  private const string BundlesPath = "api/bundles/";
  private const string SheetsPath = "api/sheets/";
  private const string IndexStatusPath = "api/status/index";
  private const string UploadsPath = "api/uploads";
  private const string PrincipalsPath = "api/principals";
  private const string MePath = "api/me";
  private const string TagsPath = "api/tags?includeArchived=true";
  private const string AccessTagsPath = "api/access-tags";
  private const string CreateTagPath = "api/tags";
  private const string BulkTagsPath = "api/bundles/tags";
  private const string BulkTypePath = "api/bundles/document-type";
  private const string BulkPropertiesPath = "api/bundles/properties";
  private const string StatusesPath = "api/statuses?includeArchived=true";
  private const string AdminStatusesPath = "api/admin/statuses";
  private const string UsedFiltersPath = "api/search/used-filters";
  private const string DocumentTypesPath = "api/document-types?includeArchived=true";
  private const string AdminTagsPath = "api/admin/tags";
  private const string AdminDocumentTypesPath = "api/admin/document-types";
  private const string AdminAccessTagsPath = "api/admin/access-tags";
  private const string HealthPath = "api/admin/health";
  private const string HealthSummaryPath = "api/admin/health/summary";
  private const string OutboxPath = "api/admin/outbox";
  private const string RemoveInstancesPath = "api/admin/health/instances/remove";
  private const string DeadLetterRetryPath = "api/admin/outbox/dead-letters/retry";
  private const string UploadStatsPath = "api/admin/stats/uploads";
  private const string StageTimesPath = "api/admin/stats/stage-times";
  private const string SearchIndexPath = "api/admin/search-index";
  private const string SearchClusterPath = "api/admin/search-cluster";
  private const string RebuildsPath = "api/admin/search-index/rebuilds";
  private const string SearchIndexSettingsPath = "api/admin/search-index/settings";
  private const int MaxServerMessageLength = 300;

  // How a day without a time is sent, and the value that asks for documents without one.
  private const string DayFormat = "yyyy-MM-dd";
  private const string NoneValue = "none";

  private const string UnreachableMessage = "The API cannot be reached.";
  private const string UnreadableMessage = "The API's answer could not be read.";

  /// <summary>The largest page PDF the client accepts (the upload limit).</summary>
  public const long MaxPagePdfBytes = 50L * 1024 * 1024;

  /// <summary>The sentence shown when a page's rendition is missing (404).</summary>
  public const string PageNotAvailableMessage = "This page isn't available.";

  /// <summary>The sentence shown when a page is larger than <see cref="MaxPagePdfBytes"/>.</summary>
  public const string PageTooLargeMessage = "This page is too large to show (over 50 MB).";

  /// <summary>The largest thumbnail the client accepts.</summary>
  public const long MaxThumbnailBytes = 2L * 1024 * 1024;

  /// <summary>The sentence shown when a sheet's thumbnail is missing (404).</summary>
  public const string ThumbnailNotAvailableMessage = "This thumbnail isn't available.";

  /// <summary>The sentence shown when a thumbnail is larger than <see cref="MaxThumbnailBytes"/>.</summary>
  public const string ThumbnailTooLargeMessage = "This thumbnail is too large to show (over 2 MB).";

  /// <summary>
  /// How long a page or thumbnail request keeps asking again while the API answers 503 with
  /// <c>Retry-After</c> (the rendition is being rendered); then it shows the "not available" sentence.
  /// </summary>
  public static readonly TimeSpan RenderingWaitLimit = TimeSpan.FromSeconds(15);

  /// <summary>The shortest wait between two requests for a rendition that is being rendered.</summary>
  public static readonly TimeSpan MinRenderingWait = TimeSpan.FromMilliseconds(500);

  private readonly HttpClient _httpClient;
  private readonly TimeProvider _timeProvider;

  public ScriniumApiClient(HttpClient httpClient, TimeProvider timeProvider)
  {
    ArgumentNullException.ThrowIfNull(httpClient);
    ArgumentNullException.ThrowIfNull(timeProvider);
    _httpClient = httpClient;
    _timeProvider = timeProvider;
  }

  public async Task<ApiStatus> ProbeAsync(CancellationToken ct = default)
  {
    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpResponseMessage response = await _httpClient.GetAsync(ProbePath, timeout.Token))
      {
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
          return ApiStatus.SignInRequired;
        }

        return response.IsSuccessStatusCode ? ApiStatus.Reachable : ApiStatus.Error;
      }
    }
    catch (HttpRequestException)
    {
      return ApiStatus.Unreachable;
    }
    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
    {
      // Not the caller's cancellation: a timeout.
      return ApiStatus.Unreachable;
    }
  }

  public async Task<SearchPage> SearchAsync(string query, SearchFilters filters, SearchSort sort, int offset, int limit, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(query);
    ArgumentNullException.ThrowIfNull(filters);

    List<KeyValuePair<string, string>> parameters =
    [
      new("q", query),
      new("offset", offset.ToString(CultureInfo.InvariantCulture)),
      new("limit", limit.ToString(CultureInfo.InvariantCulture)),
    ];
    if (SortParameter(sort) is string sortValue)
    {
      parameters.Add(new("sort", sortValue));
    }

    AddFilterParameters(parameters, filters);
    AddTimeZone(parameters);
    return await SendSearchAsync(parameters, ct);
  }

  // SEARCH-6: the day filters (and the facets' histogram) use the desktop's own days. UTC, the server's default, and a
  // zone without an IANA id leave tz out.
  private void AddTimeZone(List<KeyValuePair<string, string>> parameters)
  {
    string? zone = IanaTimeZone.IdOf(_timeProvider.LocalTimeZone);
    if (zone is not null && !IanaTimeZone.IsUtc(zone))
    {
      parameters.Add(new KeyValuePair<string, string>("tz", zone));
    }
  }

  public async Task<SearchPage> FindInDocumentAsync(string query, long documentNumber, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(query);

    List<KeyValuePair<string, string>> parameters =
    [
      new("q", query),
      new("offset", "0"),
      new("limit", "1"),
      new("pages", IScriniumApiClient.FindMatchingPagesLimit.ToString(CultureInfo.InvariantCulture)),

      // Find steps through the pages that have every word, not those with any.
      new("scope", "page"),
    ];
    AddFilterParameters(parameters, new SearchFilters { DocumentNumbers = [documentNumber] });
    return await SendSearchAsync(parameters, ct);
  }

  public async Task<SearchFacets> GetSearchFacetsAsync(string query, SearchFilters filters, FacetLimits limits, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(query);
    ArgumentNullException.ThrowIfNull(filters);
    ArgumentNullException.ThrowIfNull(limits);

    List<KeyValuePair<string, string>> parameters =
    [
      new("q", query),
      new("tagLimit", limits.Tags.ToString(CultureInfo.InvariantCulture)),
      new("uploaderLimit", limits.Uploaders.ToString(CultureInfo.InvariantCulture)),
      new("authorLimit", limits.Authors.ToString(CultureInfo.InvariantCulture)),
      new("assigneeLimit", limits.Assignees.ToString(CultureInfo.InvariantCulture)),
    ];
    AddFilterParameters(parameters, filters);
    AddTimeZone(parameters);
    string path = SearchFacetsPath + BuildQueryString(parameters);

    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpResponseMessage response = await _httpClient.GetAsync(path, timeout.Token))
      {
        await ThrowIfFailedAsync(response, timeout.Token);
        SearchFacets? facets = await ReadJsonAsync<SearchFacets>(response, timeout.Token);
        if (facets is not { DocumentTypes: not null, FileTypes: not null, Tags: not null, UploadedBy: not null, Uploaded.Buckets: not null })
        {
          throw new ScriniumApiException(UnreadableMessage, response.StatusCode);
        }

        return facets;
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  private async Task<SearchPage> SendSearchAsync(List<KeyValuePair<string, string>> parameters, CancellationToken ct)
  {
    string path = SearchPath + BuildQueryString(parameters);

    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpResponseMessage response = await _httpClient.GetAsync(path, timeout.Token))
      {
        await ThrowIfFailedAsync(response, timeout.Token);
        SearchPage? page = await ReadJsonAsync<SearchPage>(response, timeout.Token);
        if (page?.Hits is null)
        {
          throw new ScriniumApiException(UnreadableMessage, response.StatusCode);
        }

        return page;
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  /// <summary>
  /// Returns the API's <c>sort</c> value for an order, or <c>null</c> for relevance (the API's default,
  /// so it isn't sent).
  /// </summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="sort"/> isn't a known order.</exception>
  public static string? SortParameter(SearchSort sort) => sort switch
  {
    SearchSort.Relevance => null,
    SearchSort.UploadedNewest => "uploaded_desc",
    SearchSort.UploadedOldest => "uploaded_asc",
    SearchSort.DocumentNumberAscending => "doc_number_asc",
    SearchSort.DocumentNumberDescending => "doc_number_desc",
    SearchSort.TitleAscending => "title_asc",
    SearchSort.TitleDescending => "title_desc",
    SearchSort.AuthorAscending => "author_asc",
    SearchSort.AuthorDescending => "author_desc",
    SearchSort.PagesAscending => "pages_asc",
    SearchSort.PagesDescending => "pages_desc",
    SearchSort.FileTypeAscending => "file_type_asc",
    SearchSort.DueAscending => "due_asc",
    SearchSort.DueDescending => "due_desc",
    SearchSort.DocumentDateAscending => "document_date_asc",
    SearchSort.DocumentDateDescending => "document_date_desc",
    SearchSort.FileTypeDescending => "file_type_desc",
    _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, "Unknown search order."),
  };

  /// <remarks><paramref name="content"/> is read to its end and disposed with the request.</remarks>
  public async Task<UploadAccepted> UploadAsync(Stream content, string fileName, string contentType, UploadChoice choice, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(content);
    ArgumentNullException.ThrowIfNull(choice);
    ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
    ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

    try
    {
      using (MultipartFormDataContent form = new())
      {
        StreamContent file = new(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);
        if (choice.DocumentTypeId is { } typeId)
        {
          form.Add(new StringContent(typeId.ToString()), "documentTypeId");
        }

        foreach (Guid tagId in choice.TagIds)
        {
          form.Add(new StringContent(tagId.ToString()), "tag");
        }

        // Bounded by the HttpClient's timeout (UploadTimeout), not by ApiTimeout.
        using (HttpResponseMessage response = await _httpClient.PostAsync(UploadPath, form, ct))
        {
          await ThrowIfFailedAsync(response, ct);
          string body = await response.Content.ReadAsStringAsync(ct);
          return ParseUploadAccepted(body) ?? throw new ScriniumApiException(UnreadableMessage, response.StatusCode);
        }
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  public async Task<UploadStatus> GetUploadStatusAsync(Guid jobId, CancellationToken ct = default)
  {
    string path = UploadStatusPath + Uri.EscapeDataString(jobId.ToString());

    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpResponseMessage response = await _httpClient.GetAsync(path, timeout.Token))
      {
        await ThrowIfFailedAsync(response, timeout.Token);
        string body = await response.Content.ReadAsStringAsync(timeout.Token);
        return ParseUploadStatus(body) ?? throw new ScriniumApiException(UnreadableMessage, response.StatusCode);
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  public async Task<BundleSheets> GetBundleSheetsAsync(Guid bundleId, CancellationToken ct = default)
  {
    string path = BundlesPath + Uri.EscapeDataString(bundleId.ToString()) + "/sheets";

    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpResponseMessage response = await _httpClient.GetAsync(path, timeout.Token))
      {
        await ThrowIfFailedAsync(response, timeout.Token);
        BundleSheets? bundle = await ReadJsonAsync<BundleSheets>(response, timeout.Token);
        // A missing number reads as 0; every bundle has a number of at least 1.
        if (bundle?.Sheets is null || bundle.DocumentNumber < 1)
        {
          throw new ScriniumApiException(UnreadableMessage, response.StatusCode);
        }

        return bundle;
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  public Task<BundleDetails> GetBundleDetailsAsync(Guid bundleId, CancellationToken ct = default) =>
    GetJsonAsync<BundleDetails>(
      BundlesPath + Uri.EscapeDataString(bundleId.ToString()),
      d => d.DocumentNumber >= 1 && d.DisplayTitle is not null && d.CreatedBy is not null && d.Files is not null && d.Text is not null && d.Access is not null,
      ct);

  public Task<BundleMetadata> GetBundleMetadataAsync(Guid bundleId, CancellationToken ct = default) =>
    GetJsonAsync<BundleMetadata>(
      BundlesPath + Uri.EscapeDataString(bundleId.ToString()) + "/metadata",
      m => m.Files is not null && m.Files.All(f => f is { FileName: not null, Entries: not null } && f.Entries.All(e => e is { Key: not null, Value: not null })),
      ct);

  public Task<SimilarDocuments> GetSimilarAsync(Guid bundleId, int limit, CancellationToken ct = default)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
    ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, IScriniumApiClient.SimilarLimit);
    List<KeyValuePair<string, string>> parameters = [new("limit", limit.ToString(CultureInfo.InvariantCulture))];
    return GetJsonAsync<SimilarDocuments>(
      BundlesPath + Uri.EscapeDataString(bundleId.ToString()) + "/similar" + BuildQueryString(parameters),
      s => s.Hits is not null && s.Hits.All(h => h is not null),
      ct);
  }

  public Task<SheetText> GetSheetTextAsync(Guid sheetId, CancellationToken ct = default) =>
    GetJsonAsync<SheetText>(
      SheetsPath + Uri.EscapeDataString(sheetId.ToString()) + "/text",
      t => t.Source is not null && t.Barcodes is not null && t.Barcodes.All(b => b is { Type: not null, Value: not null }),
      ct);

  public Task<IndexStatus> GetIndexStatusAsync(CancellationToken ct = default) =>
    GetJsonAsync<IndexStatus>(IndexStatusPath, s => s.PendingChanges >= 0 && s.FailedChanges >= 0, ct);

  public Task<UploadList> ListUploadsAsync(UploadListFilter filter, string? after, int limit, CancellationToken ct = default)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
    List<KeyValuePair<string, string>> parameters = [new("filter", FilterParameter(filter)), new("limit", limit.ToString(CultureInfo.InvariantCulture))];
    AddIfSet(parameters, "after", after);
    return GetJsonAsync<UploadList>(UploadsPath + BuildQueryString(parameters), l => l.Items is not null && l.Counts is not null && l.Items.All(IsComplete), ct);
  }

  public Task<UploadDetails> GetUploadAsync(Guid jobId, CancellationToken ct = default) =>
    GetJsonAsync<UploadDetails>(
      UploadsPath + "/" + Uri.EscapeDataString(jobId.ToString()),
      d => d.Upload is not null && IsComplete(d.Upload) && d.Events is not null && d.Events.All(e => e is { Kind: not null }),
      ct);

  public async Task<UploadEntry> RetryUploadAsync(Guid jobId, CancellationToken ct = default)
  {
    string path = UploadsPath + "/" + Uri.EscapeDataString(jobId.ToString()) + "/retry";
    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpResponseMessage response = await _httpClient.PostAsync(path, null, timeout.Token))
      {
        await ThrowIfFailedAsync(response, timeout.Token);
        UploadEntry? entry = await ReadJsonAsync<UploadEntry>(response, timeout.Token);
        return entry is not null && IsComplete(entry) ? entry : throw new ScriniumApiException(UnreadableMessage, response.StatusCode);
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  public Task<BundleAccess> GetBundleAccessAsync(Guid bundleId, CancellationToken ct = default) =>
    GetJsonAsync<BundleAccess>(AccessPath(bundleId), IsComplete, ct);

  public Task<BundleAccess> UpdateBundleAccessAsync(Guid bundleId, IReadOnlyList<AccessChange> entries, IReadOnlyList<Guid> remove, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(entries);
    ArgumentNullException.ThrowIfNull(remove);
    return SendJsonAsync<BundleAccess>(HttpMethod.Put, AccessPath(bundleId), new { entries, remove }, IsComplete, ct);
  }

  public Task<BundleAccess> UpdateBundleAccessAsync(Guid bundleId, IReadOnlyList<AccessChange> entries, IReadOnlyList<Guid> remove, IReadOnlyList<Guid> removeRows, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(entries);
    ArgumentNullException.ThrowIfNull(remove);
    ArgumentNullException.ThrowIfNull(removeRows);
    return SendJsonAsync<BundleAccess>(HttpMethod.Put, AccessPath(bundleId), new { entries, remove, removeRows }, IsComplete, ct);
  }

  public async Task<IReadOnlyList<PrincipalSummary>> SearchPrincipalsAsync(string query, int limit, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(query);
    ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
    List<KeyValuePair<string, string>> parameters = [new("kinds", "user,group"), new("limit", limit.ToString(CultureInfo.InvariantCulture))];
    AddIfSet(parameters, "query", query);
    return await GetJsonAsync<List<PrincipalSummary>>(PrincipalsPath + BuildQueryString(parameters), l => l.All(IsComplete), ct);
  }

  public Task<PrincipalSummary> RegisterGroupAsync(string groupId, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
    return SendJsonAsync<PrincipalSummary>(HttpMethod.Post, PrincipalsPath + "/groups", new { groupId = groupId.Trim() }, IsComplete, ct);
  }

  /// <summary>The <c>filter</c> parameter of <c>GET /api/uploads</c> for <paramref name="filter"/>.</summary>
  public static string FilterParameter(UploadListFilter filter) => filter switch
  {
    UploadListFilter.All => "all",
    UploadListFilter.InProgress => "in_progress",
    UploadListFilter.Failed => "failed",
    UploadListFilter.Mine => "mine",
    _ => throw new ArgumentOutOfRangeException(nameof(filter), filter, "Unknown upload filter."),
  };

  // The fields the Processing screen can't do without.
  private static bool IsComplete(UploadEntry entry) =>
    entry is { ContentType: not null, UploadedBy: not null, State: not null, Stages: not null }
    && (entry.FileName is not null || !entry.CanRead)
    && entry.Stages.All(s => s is { Name: not null, State: not null });

  private static string AccessPath(Guid bundleId) => BundlesPath + Uri.EscapeDataString(bundleId.ToString()) + "/access";

  private static bool IsComplete(BundleAccess access) =>
    access.Entries is not null && access.Entries.All(e => e is { Kind: not null, DisplayName: not null, Level: not null, Source: not null });

  private static bool IsComplete(PrincipalSummary principal) => principal is { Kind: not null, DisplayName: not null };

  // Only the fields being set are in the body: a field left out stays, a null clears it.
  private static JsonObject PropertiesBody(BundlePropertiesChange change)
  {
    JsonObject body = new();
    AddIf(change.SetsTitle, "title", change.Title);
    AddIf(change.SetsDocumentType, "documentTypeId", change.DocumentTypeId?.ToString());
    AddIf(change.SetsStatus, "statusId", change.StatusId?.ToString());
    AddIf(change.SetsAssignedTo, "assignedToId", change.AssignedToId?.ToString());
    AddIf(change.SetsDocumentDate, "documentDate", FormatDay(change.DocumentDate));
    AddIf(change.SetsDueDate, "dueDate", FormatDay(change.DueDate));
    AddIf(change.SetsExpiresDate, "expiresDate", FormatDay(change.ExpiresDate));
    return body;

    void AddIf(bool sets, string name, string? value)
    {
      if (sets)
      {
        body[name] = value;
      }
    }
  }

  public async Task<BundlePropertiesSave> UpdateBundlePropertiesAsync(Guid bundleId, long expectedVersion, BundlePropertiesChange change, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(change);

    JsonObject body = PropertiesBody(change);
    string path = BundlesPath + Uri.EscapeDataString(bundleId.ToString()) + "/properties";
    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpRequestMessage request = new(HttpMethod.Patch, path) { Content = JsonContent.Create(body, options: JsonSerializerOptions.Web) })
      {
        request.Headers.IfMatch.Add(new EntityTagHeaderValue(QuotedVersion(expectedVersion)));
        using (HttpResponseMessage response = await _httpClient.SendAsync(request, timeout.Token))
        {
          bool conflict = response.StatusCode == HttpStatusCode.PreconditionFailed;
          if (!conflict)
          {
            await ThrowIfFailedAsync(response, timeout.Token);
          }

          BundleProperties? properties = await ReadJsonAsync<BundleProperties>(response, timeout.Token);
          return properties is not null && properties.PropertiesVersion >= 1
            ? new BundlePropertiesSave(properties, conflict)
            : throw new ScriniumApiException(UnreadableMessage, response.StatusCode);
        }
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  public Task AddBundleTagAsync(Guid bundleId, Guid tagId, CancellationToken ct = default) =>
    SendWithoutBodyAsync(HttpMethod.Put, BundleTagPath(bundleId, tagId), ct);

  public async Task<TagRemoval?> RemoveBundleTagAsync(Guid bundleId, Guid tagId, CancellationToken ct = default)
  {
    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpRequestMessage request = new(HttpMethod.Delete, BundleTagPath(bundleId, tagId)))
      using (HttpResponseMessage response = await _httpClient.SendAsync(request, timeout.Token))
      {
        await ThrowIfFailedAsync(response, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NoContent || response.Content.Headers.ContentLength == 0)
        {
          return null;
        }

        return await ReadJsonAsync<TagRemoval>(response, timeout.Token);
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  public async Task<IReadOnlyList<AccessTagEffectLine>> GetTagEffectAsync(Guid bundleId, Guid tagId, bool add, CancellationToken ct = default)
  {
    string path = BundleTagPath(bundleId, tagId) + "/effect?change=" + (add ? "add" : "remove");
    return (await GetJsonAsync<AccessTagEffectWire>(path, IsComplete, ct)).Lines ?? [];
  }

  public async Task<IReadOnlyList<AccessTagEffectLine>> GetBulkTagEffectAsync(IReadOnlyList<Guid> bundleIds, IReadOnlyList<Guid> add, IReadOnlyList<Guid> remove, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleIds);
    ArgumentNullException.ThrowIfNull(add);
    ArgumentNullException.ThrowIfNull(remove);
    return (await SendJsonAsync<AccessTagEffectWire>(HttpMethod.Post, BulkTagsPath + "/effect", new { bundleIds, add, remove }, IsComplete, ct)).Lines ?? [];
  }

  public Task<MetadataList<AccessTagSummary>?> GetAccessTagsAsync(string? ifNoneMatch, CancellationToken ct = default) =>
    GetListAsync<AccessTagSummary>(AccessTagsPath, ifNoneMatch, t => t is { Name: not null, Color: not null, Grants: not null } && t.Grants.All(g => g is { GroupName: not null, Level: not null }), ct);

  private static bool IsComplete(AccessTagEffectWire effect) => effect.Lines is null || effect.Lines.All(l => l is { Kind: not null, Text: not null });

  private sealed record AccessTagEffectWire(IReadOnlyList<AccessTagEffectLine>? Lines);

  public Task<AddableTags> GetAddableTagsAsync(Guid bundleId, CancellationToken ct = default) =>
    GetJsonAsync<AddableTags>(
      BundlesPath + Uri.EscapeDataString(bundleId.ToString()) + "/tags/addable",
      a => a.Tags is not null && a.Tags.All(t => t is { Name: not null, Color: not null }),
      ct);

  public async Task<TagCreated> CreateTagAsync(string name, string color, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(name);
    ArgumentException.ThrowIfNullOrWhiteSpace(color);
    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpRequestMessage request = new(HttpMethod.Post, CreateTagPath) { Content = JsonContent.Create(new { name, color }, options: JsonSerializerOptions.Web) })
      using (HttpResponseMessage response = await _httpClient.SendAsync(request, timeout.Token))
      {
        // 409 carries the tag that already has the name.
        bool existed = response.StatusCode == HttpStatusCode.Conflict;
        if (!existed)
        {
          await ThrowIfFailedAsync(response, timeout.Token);
        }

        TagSummary? tag = await ReadJsonAsync<TagSummary>(response, timeout.Token);
        return tag is { Name: not null, Color: not null } && tag.Id != Guid.Empty
          ? new TagCreated(tag, existed)
          : throw new ScriniumApiException(UnreadableMessage, response.StatusCode);
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  public async Task<IReadOnlyList<BulkTagsResult>> ChangeTagsAsync(IReadOnlyList<Guid> bundleIds, IReadOnlyList<Guid> add, IReadOnlyList<Guid> remove, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleIds);
    ArgumentNullException.ThrowIfNull(add);
    ArgumentNullException.ThrowIfNull(remove);
    BulkAnswer<BulkTagsWire> answer = await SendJsonAsync<BulkAnswer<BulkTagsWire>>(
      HttpMethod.Post,
      BulkTagsPath,
      new { bundleIds, add, remove },
      a => a.Results is not null && a.Results.All(r => r.Outcome is not null && TryParseOutcome(r.Outcome, out _)),
      ct);
    return (answer.Results ?? []).Select(r => new BulkTagsResult(r.BundleId, ParseOutcome(r.Outcome), r.Added ?? [], r.Removed ?? [], r.Reason)).ToList();
  }

  public async Task<IReadOnlyList<BulkTypeResult>> SetDocumentTypeAsync(IReadOnlyList<Guid> bundleIds, Guid? documentTypeId, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleIds);
    BulkAnswer<BulkTypeWire> answer = await SendJsonAsync<BulkAnswer<BulkTypeWire>>(
      HttpMethod.Post,
      BulkTypePath,
      new { bundleIds, documentTypeId },
      a => a.Results is not null && a.Results.All(r => r.Outcome is not null && TryParseOutcome(r.Outcome, out _)),
      ct);
    return (answer.Results ?? []).Select(r => new BulkTypeResult(r.BundleId, ParseOutcome(r.Outcome), r.PreviousDocumentTypeId, r.Reason, r.PreviousStatusId)).ToList();
  }

  public async Task<BulkPropertiesAnswer> ChangePropertiesAsync(IReadOnlyList<Guid> bundleIds, BundlePropertiesChange change, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(bundleIds);
    ArgumentNullException.ThrowIfNull(change);
    JsonObject body = PropertiesBody(change);
    body["bundleIds"] = new JsonArray([.. bundleIds.Select(id => JsonValue.Create(id))]);
    BulkPropertiesAnswerWire answer = await SendJsonAsync<BulkPropertiesAnswerWire>(
      HttpMethod.Post,
      BulkPropertiesPath,
      body,
      a => a.Results is not null && a.Results.All(r => r.Outcome is not null && TryParseOutcome(r.Outcome, out _)),
      ct);
    return new BulkPropertiesAnswer(
      [.. (answer.Results ?? []).Select(r => new BulkPropertiesResult(r.BundleId, ParseOutcome(r.Outcome), ReadPrevious(r.Previous), r.Reason))],
      answer.MayNotOpen);
  }

  // The values before the change, by the field names PropertiesBody sends.
  private static BundlePropertiesChange? ReadPrevious(IReadOnlyDictionary<string, string?>? previous)
  {
    BundlePropertiesChange change = new();
    foreach (KeyValuePair<string, string?> field in previous ?? new Dictionary<string, string?>())
    {
      change = field.Key switch
      {
        "documentTypeId" => change with { SetsDocumentType = true, DocumentTypeId = ReadId(field.Value) },
        "statusId" => change with { SetsStatus = true, StatusId = ReadId(field.Value) },
        "assignedToId" => change with { SetsAssignedTo = true, AssignedToId = ReadId(field.Value) },
        "documentDate" => change with { SetsDocumentDate = true, DocumentDate = ReadDay(field.Value) },
        "dueDate" => change with { SetsDueDate = true, DueDate = ReadDay(field.Value) },
        "expiresDate" => change with { SetsExpiresDate = true, ExpiresDate = ReadDay(field.Value) },
        _ => change,
      };
    }

    return change.IsEmpty ? null : change;

    static Guid? ReadId(string? value) => value is null ? null
      : Guid.TryParse(value, out Guid id) ? id
      : throw new ScriniumApiException(UnreadableMessage);

    static DateOnly? ReadDay(string? value) => value is null ? null
      : DateOnly.TryParseExact(value, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day) ? day
      : throw new ScriniumApiException(UnreadableMessage);
  }

  public async Task<IReadOnlyList<BundleAssignee>> SearchAssigneesAsync(Guid bundleId, string query, int limit, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(query);
    ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
    List<KeyValuePair<string, string>> parameters = [new("limit", limit.ToString(CultureInfo.InvariantCulture))];
    AddIfSet(parameters, "query", query);
    return await GetJsonAsync<List<BundleAssignee>>(
      BundlesPath + Uri.EscapeDataString(bundleId.ToString()) + "/assignees" + BuildQueryString(parameters),
      l => l.All(a => a is { Kind: not null, DisplayName: not null }),
      ct);
  }

  public Task<UsedFilters> GetUsedFiltersAsync(CancellationToken ct = default) =>
    GetJsonAsync<UsedFilters>(UsedFiltersPath, _ => true, ct);

  // The API's outcome names: changed, unchanged, forbidden, notFound.
  private static bool TryParseOutcome(string? value, out BulkOutcome outcome) =>
    Enum.TryParse(value, ignoreCase: true, out outcome) && Enum.IsDefined(outcome) && !int.TryParse(value, CultureInfo.InvariantCulture, out _);

  private static BulkOutcome ParseOutcome(string? value) =>
    TryParseOutcome(value, out BulkOutcome outcome) ? outcome : throw new ScriniumApiException(UnreadableMessage);

  // An entity tag is the version in quotes, e.g. "7" with its quotes.
  private static string QuotedVersion(long version) =>
    string.Concat("\u0022", version.ToString(CultureInfo.InvariantCulture), "\u0022");

  private static string BundleTagPath(Guid bundleId, Guid tagId) =>
    BundlesPath + Uri.EscapeDataString(bundleId.ToString()) + "/tags/" + Uri.EscapeDataString(tagId.ToString());

  private async Task SendWithoutBodyAsync(HttpMethod method, string path, CancellationToken ct)
  {
    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpRequestMessage request = new(method, path))
      using (HttpResponseMessage response = await _httpClient.SendAsync(request, timeout.Token))
      {
        await ThrowIfFailedAsync(response, timeout.Token);
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  public Task<MetadataList<TagSummary>?> GetTagsAsync(string? ifNoneMatch, CancellationToken ct = default) =>
    GetListAsync<TagSummary>(TagsPath, ifNoneMatch, t => t is { Name: not null, Color: not null }, ct);

  public Task<MetadataList<DocumentTypeSummary>?> GetDocumentTypesAsync(string? ifNoneMatch, CancellationToken ct = default) =>
    GetListAsync<DocumentTypeSummary>(DocumentTypesPath, ifNoneMatch, t => t is { Name: not null }, ct);

  public Task<MetadataList<StatusSummary>?> GetStatusesAsync(string? ifNoneMatch, CancellationToken ct = default) =>
    GetListAsync<StatusSummary>(StatusesPath, ifNoneMatch, s => s is { Name: not null, Category: not null }, ct);

  public Task<IReadOnlyList<AdminListEntry>> GetAdminListAsync(MetadataListKind kind, CancellationToken ct = default) =>
    GetAdminEntriesAsync(AdminListPath(kind) + "?includeArchived=true", ct);

  private async Task<IReadOnlyList<AdminListEntry>> GetAdminEntriesAsync(string path, CancellationToken ct) =>
    await GetJsonAsync<List<AdminListEntry>>(path, entries => entries.All(IsComplete), ct);

  public Task<AdminListEntry> CreateAdminListEntryAsync(MetadataListKind kind, ListEntryChange entry, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(entry);
    return SendJsonAsync<AdminListEntry>(HttpMethod.Post, AdminListPath(kind), Body(kind, entry), IsComplete, ct);
  }

  public Task<AdminListEntry> ChangeAdminListEntryAsync(MetadataListKind kind, Guid id, ListEntryChange change, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(change);
    return SendJsonAsync<AdminListEntry>(HttpMethod.Patch, AdminEntryPath(kind, id), Body(kind, change), IsComplete, ct);
  }

  public Task<AdminListEntry> ArchiveAdminListEntryAsync(MetadataListKind kind, Guid id, CancellationToken ct = default) =>
    SendJsonAsync<AdminListEntry>(HttpMethod.Post, AdminEntryPath(kind, id) + "/archive", null, IsComplete, ct);

  public Task<AdminListEntry> RestoreAdminListEntryAsync(MetadataListKind kind, Guid id, CancellationToken ct = default) =>
    SendJsonAsync<AdminListEntry>(HttpMethod.Post, AdminEntryPath(kind, id) + "/restore", null, IsComplete, ct);

  public Task DeleteAdminListEntryAsync(MetadataListKind kind, Guid id, CancellationToken ct = default) =>
    SendWithoutBodyAsync(HttpMethod.Delete, AdminEntryPath(kind, id), ct);

  private static bool IsComplete(AdminListEntry entry) => entry is { Name: not null } && entry.Id != Guid.Empty;

  public async Task<IReadOnlyList<PrincipalSummary>> SearchGroupsAsync(string query, int limit, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(query);
    ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
    List<KeyValuePair<string, string>> parameters = [new("kinds", "group"), new("limit", limit.ToString(CultureInfo.InvariantCulture))];
    AddIfSet(parameters, "query", query);
    return await GetJsonAsync<List<PrincipalSummary>>(PrincipalsPath + BuildQueryString(parameters), l => l.All(IsComplete), ct);
  }

  public async Task<IReadOnlyList<AdminAccessTag>> GetAdminAccessTagsAsync(CancellationToken ct = default) =>
    await GetJsonAsync<List<AdminAccessTag>>(AdminAccessTagsPath + "?includeArchived=true", tags => tags.All(IsComplete), ct);

  public Task<AdminAccessTag> CreateAccessTagAsync(AccessTagCreate tag, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(tag);
    object body = new
    {
      name = tag.Name,
      color = tag.Color,
      description = tag.Description,
      grants = GrantsBody(tag.Grants),
      addedBy = tag.AddedBy,
      removedBy = tag.RemovedBy,
    };
    return SendJsonAsync<AdminAccessTag>(HttpMethod.Post, AdminAccessTagsPath, body, IsComplete, ct);
  }

  public Task<AdminAccessTag> ChangeAccessTagAsync(Guid id, ListEntryChange change, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(change);
    return SendJsonAsync<AdminAccessTag>(HttpMethod.Patch, AccessTagPath(id), new { name = change.Name, color = change.Color, description = change.Description }, IsComplete, ct);
  }

  public Task<AdminAccessTag> ReplaceAccessTagGrantsAsync(Guid id, IReadOnlyList<AccessTagGrantChange> grants, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(grants);
    return SendJsonAsync<AdminAccessTag>(HttpMethod.Put, AccessTagPath(id) + "/grants", new { grants = GrantsBody(grants) }, IsComplete, ct);
  }

  public Task<AdminAccessTag> ReplaceAccessTagDelegatesAsync(Guid id, IReadOnlyList<Guid> addedBy, IReadOnlyList<Guid> removedBy, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(addedBy);
    ArgumentNullException.ThrowIfNull(removedBy);
    return SendJsonAsync<AdminAccessTag>(HttpMethod.Put, AccessTagPath(id) + "/delegates", new { addedBy, removedBy }, IsComplete, ct);
  }

  public Task<AdminAccessTag> ArchiveAccessTagAsync(Guid id, CancellationToken ct = default) =>
    SendJsonAsync<AdminAccessTag>(HttpMethod.Post, AccessTagPath(id) + "/archive", null, IsComplete, ct);

  public Task<AdminAccessTag> RestoreAccessTagAsync(Guid id, CancellationToken ct = default) =>
    SendJsonAsync<AdminAccessTag>(HttpMethod.Post, AccessTagPath(id) + "/restore", null, IsComplete, ct);

  public Task DeleteAccessTagAsync(Guid id, CancellationToken ct = default) =>
    SendWithoutBodyAsync(HttpMethod.Delete, AccessTagPath(id), ct);

  public async Task<int> GetAccessTagImpactAsync(Guid id, CancellationToken ct = default) =>
    (await GetJsonAsync<AccessTagImpactWire>(AccessTagPath(id) + "/impact", _ => true, ct)).Documents;

  public Task<RoutingMap> GetRoutingMapAsync(CancellationToken ct = default) =>
    GetJsonAsync<RoutingMap>(AdminAccessTagsPath + "/routing-map", m => m is { Groups: not null, Tags: not null, Cells: not null }, ct);

  private static string AccessTagPath(Guid id) => AdminAccessTagsPath + "/" + Uri.EscapeDataString(id.ToString());

  private static object[] GrantsBody(IReadOnlyList<AccessTagGrantChange> grants) =>
    grants.Select(g => (object)new { groupId = g.GroupId, level = g.Level, keepReadAfterHandOff = g.KeepReadAfterHandOff }).ToArray();

  private static bool IsComplete(AdminAccessTag tag) => tag is { Name: not null, Grants: not null, AddedBy: not null, RemovedBy: not null } && tag.Id != Guid.Empty;

  private sealed record AccessTagImpactWire(int Documents);

  // Each list's body has only its own fields. A type's statuses left out stay as they are.
  private static object Body(MetadataListKind kind, ListEntryChange change) => kind switch
  {
    MetadataListKind.Tags => new { name = change.Name, color = change.Color, description = change.Description },
    MetadataListKind.Statuses => new { name = change.Name, description = change.Description, category = change.Category },
    _ when change.StatusIds is not null => new { name = change.Name, description = change.Description, statusIds = change.StatusIds },
    _ => new { name = change.Name, description = change.Description },
  };

  private static string AdminListPath(MetadataListKind kind) => kind switch
  {
    MetadataListKind.Tags => AdminTagsPath,
    MetadataListKind.DocumentTypes => AdminDocumentTypesPath,
    MetadataListKind.Statuses => AdminStatusesPath,
    _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a managed list."),
  };

  private static string AdminEntryPath(MetadataListKind kind, Guid id) => AdminListPath(kind) + "/" + Uri.EscapeDataString(id.ToString());

  // GETs a cacheable list: null when the server answers 304 to If-None-Match.
  private async Task<MetadataList<T>?> GetListAsync<T>(string path, string? ifNoneMatch, Func<T, bool> isComplete, CancellationToken ct)
    where T : class
  {
    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpRequestMessage request = new(HttpMethod.Get, path))
      {
        if (!string.IsNullOrEmpty(ifNoneMatch))
        {
          request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }

        using (HttpResponseMessage response = await _httpClient.SendAsync(request, timeout.Token))
        {
          if (response.StatusCode == HttpStatusCode.NotModified)
          {
            return null;
          }

          await ThrowIfFailedAsync(response, timeout.Token);
          List<T>? items = await ReadJsonAsync<List<T>>(response, timeout.Token);
          if (items is null || items.Any(i => i is null || !isComplete(i)))
          {
            throw new ScriniumApiException(UnreadableMessage, response.StatusCode);
          }

          return new MetadataList<T>(items, response.Headers.ETag?.ToString());
        }
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  public Task<UserProfile> GetMeAsync(CancellationToken ct = default) =>
    GetJsonAsync<UserProfile>(
      MePath,
      m => m is { Permissions: not null, Groups: not null, Roles: not null }
        && m.Groups.All(g => g is { Name: not null })
        && m.Roles.All(r => r is { Key: not null, Name: not null, Through: not null }),
      ct);

  public Task<HealthReport> GetHealthAsync(CancellationToken ct = default) =>
    GetJsonAsync<HealthReport>(HealthPath, IsComplete, ct);

  public Task<HealthSummary> GetHealthSummaryAsync(CancellationToken ct = default) =>
    GetJsonAsync<HealthSummary>(HealthSummaryPath, s => s.Critical >= 0 && s.Warning >= 0, ct);

  public Task<OutboxReport> GetOutboxAsync(CancellationToken ct = default) =>
    GetJsonAsync<OutboxReport>(
      OutboxPath,
      o => o.Consumers is not null && o.DeadLetterGroups is not null && o.DeadLetterGroups.All(g => g is { Key: not null, Sample: not null, MessageTypes: not null }),
      ct);

  public async Task<int> RetryDeadLettersAsync(string? group, CancellationToken ct = default)
  {
    object body = group is null ? new { all = true } : new { group };
    RetryAnswer answer = await SendJsonAsync<RetryAnswer>(HttpMethod.Post, DeadLetterRetryPath, body, a => a.Retried >= 0, ct);
    return answer.Retried;
  }

  public async Task<int> RemoveInstancesAsync(IReadOnlyList<string> instanceIds, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(instanceIds);
    RemoveInstancesAnswer answer = await SendJsonAsync<RemoveInstancesAnswer>(HttpMethod.Post, RemoveInstancesPath, new { instanceIds }, a => a.Removed >= 0, ct);
    return answer.Removed;
  }

  public Task<UploadStats> GetUploadStatsAsync(int days, string timeZone, CancellationToken ct = default) =>
    GetJsonAsync<UploadStats>(StatsPath(UploadStatsPath, days, timeZone), s => s.Days is not null, ct);

  public Task<StageTimes> GetStageTimesAsync(int days, string timeZone, CancellationToken ct = default) =>
    GetJsonAsync<StageTimes>(StatsPath(StageTimesPath, days, timeZone), s => s.Stages is not null && s.Stages.All(t => t.Stage is not null), ct);

  public Task<SearchIndexReport> GetSearchIndexAsync(CancellationToken ct = default) =>
    GetJsonAsync<SearchIndexReport>(
      SearchIndexPath,
      r => r is { Alias: not null, Mapping: not null, RefreshInterval: not null, RecentRebuilds: not null } && r.RecentRebuilds.All(IsComplete) && (r.ActiveRebuild is null || IsComplete(r.ActiveRebuild)),
      ct);

  public Task<SearchClusterReport> GetSearchClusterAsync(CancellationToken ct = default) =>
    GetJsonAsync<SearchClusterReport>(
      SearchClusterPath,
      c => c is { Name: not null, Health: not null, Nodes: not null, Shards: not null } && c.Nodes.All(n => n is { Name: not null, Roles: not null }) && c.Shards.All(s => s is { Index: not null, State: not null }),
      ct);

  public Task<SearchIndexRebuild> StartSearchIndexRebuildAsync(int shards, int replicas, CancellationToken ct = default) =>
    SendJsonAsync<SearchIndexRebuild>(HttpMethod.Post, RebuildsPath, new { shards, replicas }, IsComplete, ct);

  public Task<SearchIndexRebuild> CancelSearchIndexRebuildAsync(Guid rebuildId, CancellationToken ct = default) =>
    SendJsonAsync<SearchIndexRebuild>(HttpMethod.Delete, RebuildsPath + "/" + Uri.EscapeDataString(rebuildId.ToString("D")), null, IsComplete, ct);

  public Task<SearchIndexSettingsResult> ChangeSearchIndexSettingsAsync(int replicas, string refreshInterval, CancellationToken ct = default)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(refreshInterval);
    return SendJsonAsync<SearchIndexSettingsResult>(HttpMethod.Put, SearchIndexSettingsPath, new { replicas, refreshInterval }, r => r is { Index: not null, RefreshInterval: not null }, ct);
  }

  private static string StatsPath(string path, int days, string timeZone)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);
    ArgumentException.ThrowIfNullOrWhiteSpace(timeZone);
    return path + BuildQueryString([new("days", days.ToString(CultureInfo.InvariantCulture)), new("tz", timeZone)]);
  }

  private static bool IsComplete(HealthReport report) =>
    report is { Checks: not null, Instances: not null, Problems: not null, Outbox: not null, Processing: not null, Capacity: not null }
    && report.Checks.All(IsComplete)
    && report.Instances.All(i => i is { InstanceId: not null, Service: not null, Host: not null, Version: not null, State: not null, Checks: not null } && i.Checks.All(IsComplete))
    && report.Problems.All(p => p is { Code: not null, Severity: not null, Title: not null, Explanation: not null, Action: not null })
    && report.Outbox.All(o => o.Consumer is not null)
    && report.Processing is { Stages: not null, RunningByInstance: not null, Stuck: not null, Failures: not null }
    && report.Processing.Stages.All(s => s.Stage is not null)
    && report.Processing.Stuck.All(s => s.Stage is not null)
    && report.Processing.Failures.All(f => f is { Stage: not null, Reason: not null })
    && report.Capacity is { Nodes: not null, LargestTables: not null }
    && report.Capacity.Nodes.All(n => n is { Name: not null, Level: not null })
    && report.Capacity.LargestTables.All(t => t.Name is not null)
    && report.Searches is { Host: not null, BucketSeconds: > 0, Buckets: not null }
    && report.Searches.Buckets.All(b => b is { Searches: not null, FilterCounts: not null });

  private static bool IsComplete(DependencyCheck check) => check is { Name: not null, Status: not null, Description: not null };

  private static bool IsComplete(SearchIndexRebuild rebuild) => rebuild.State is not null;

  // Sends a JSON body and reads a JSON answer; one that is missing or fails isComplete is unreadable.
  private async Task<T> SendJsonAsync<T>(HttpMethod method, string path, object? body, Func<T, bool> isComplete, CancellationToken ct)
    where T : class
  {
    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpRequestMessage request = new(method, path) { Content = body is null ? null : JsonContent.Create(body, options: JsonSerializerOptions.Web) })
      using (HttpResponseMessage response = await _httpClient.SendAsync(request, timeout.Token))
      {
        await ThrowIfFailedAsync(response, timeout.Token);
        T? answer = await ReadJsonAsync<T>(response, timeout.Token);
        return answer is not null && isComplete(answer) ? answer : throw new ScriniumApiException(UnreadableMessage, response.StatusCode);
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  // GETs a JSON body; one that is missing or fails isComplete is unreadable.
  private async Task<T> GetJsonAsync<T>(string path, Func<T, bool> isComplete, CancellationToken ct)
    where T : class
  {
    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpResponseMessage response = await _httpClient.GetAsync(path, timeout.Token))
      {
        await ThrowIfFailedAsync(response, timeout.Token);
        T? body = await ReadJsonAsync<T>(response, timeout.Token);
        if (body is null || !isComplete(body))
        {
          throw new ScriniumApiException(UnreadableMessage, response.StatusCode);
        }

        return body;
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  public Task<byte[]> GetPagePdfAsync(Guid sheetId, CancellationToken ct = default) =>
    GetRenditionAsync(sheetId, "page", new RenditionLimits(MaxPagePdfBytes, PageNotAvailableMessage, PageTooLargeMessage), ct);

  public Task<byte[]> GetThumbnailAsync(Guid sheetId, CancellationToken ct = default) =>
    GetRenditionAsync(sheetId, "thumbnail", new RenditionLimits(MaxThumbnailBytes, ThumbnailNotAvailableMessage, ThumbnailTooLargeMessage), ct);

  private async Task<byte[]> GetRenditionAsync(Guid sheetId, string kind, RenditionLimits limits, CancellationToken ct)
  {
    string path = SheetsPath + Uri.EscapeDataString(sheetId.ToString()) + "/renditions/" + Uri.EscapeDataString(kind);
    DateTimeOffset giveUpAt = _timeProvider.GetUtcNow() + RenderingWaitLimit;

    while (true)
    {
      RenditionAnswer answer = await TryGetRenditionAsync(path, limits, ct);
      if (answer.Bytes is not null)
      {
        return answer.Bytes;
      }

      // 503 with Retry-After: the server is rendering it (RENDER-1). Ask again after the wait,
      // unless that would go past the limit; then the rendition counts as not available.
      TimeSpan wait = answer.RetryAfter;
      if (_timeProvider.GetUtcNow() + wait > giveUpAt)
      {
        throw new ScriniumApiException(limits.NotAvailableMessage, HttpStatusCode.ServiceUnavailable);
      }

      await Task.Delay(wait, _timeProvider, ct);
    }
  }

  // The rendition's bytes, or how long to wait when the server is rendering it.
  private async Task<RenditionAnswer> TryGetRenditionAsync(string path, RenditionLimits limits, CancellationToken ct)
  {
    try
    {
      using (CancellationTokenSource timeout = CreateApiTimeout(ct))
      using (HttpResponseMessage response = await _httpClient.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, timeout.Token))
      {
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
          throw new ScriniumApiException(limits.NotAvailableMessage, response.StatusCode);
        }

        if (response.StatusCode == HttpStatusCode.ServiceUnavailable && ReadRetryAfter(response) is TimeSpan retryAfter)
        {
          return new RenditionAnswer(null, retryAfter);
        }

        await ThrowIfFailedAsync(response, timeout.Token);
        if (response.Content.Headers.ContentLength > limits.MaxBytes)
        {
          throw new ScriniumApiException(limits.TooLargeMessage, response.StatusCode);
        }

        return new RenditionAnswer(await ReadLimitedAsync(response, limits, timeout.Token), TimeSpan.Zero);
      }
    }
    catch (HttpRequestException ex)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
    catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
    {
      throw new ScriniumApiException(UnreachableMessage, null, ex);
    }
  }

  // Retry-After as seconds or as a date; a date in the past means "now". Waits shorter than
  // MinRenderingWait are raised to it, so a server answering 0 is not asked in a tight loop.
  private TimeSpan? ReadRetryAfter(HttpResponseMessage response)
  {
    RetryConditionHeaderValue? header = response.Headers.RetryAfter;
    TimeSpan? wait = header?.Delta ?? (header?.Date is DateTimeOffset date ? date - _timeProvider.GetUtcNow() : null);
    if (wait is null)
    {
      return null;
    }

    return wait.Value < MinRenderingWait ? MinRenderingWait : wait.Value;
  }

  /// <summary>
  /// Reads the upload answer: <c>{"jobId": "&lt;guid&gt;", "bundleId": "&lt;guid&gt;", "documentNumber": 10423}</c>.
  /// </summary>
  /// <param name="json">The response body.</param>
  /// <returns>The answer, or <c>null</c> when a field is missing or not valid (a number below 1).</returns>
  public static UploadAccepted? ParseUploadAccepted(string json)
  {
    ArgumentNullException.ThrowIfNull(json);

    try
    {
      using (JsonDocument document = JsonDocument.Parse(json))
      {
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
          || ReadGuid(root, "jobId") is not { } jobId
          || ReadGuid(root, "bundleId") is not { } bundleId
          || !root.TryGetProperty("documentNumber", out JsonElement number)
          || number.ValueKind != JsonValueKind.Number
          || !number.TryGetInt64(out long documentNumber)
          || documentNumber < 1)
        {
          return null;
        }

        return new UploadAccepted(jobId, bundleId, documentNumber);
      }
    }
    catch (JsonException)
    {
      return null;
    }
  }

  /// <summary>
  /// Reads an upload's status: <c>{"state": "Processing" | "Ready" | "Failed", "error": "..." | null}</c>.
  /// </summary>
  /// <param name="json">The response body.</param>
  /// <returns>The status, or <c>null</c> when the state is missing or unknown.</returns>
  public static UploadStatus? ParseUploadStatus(string json)
  {
    ArgumentNullException.ThrowIfNull(json);

    try
    {
      using (JsonDocument document = JsonDocument.Parse(json))
      {
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
          || !root.TryGetProperty("state", out JsonElement stateElement)
          || stateElement.ValueKind != JsonValueKind.String)
        {
          return null;
        }

        UploadProcessingState? state = stateElement.GetString() switch
        {
          "Processing" => UploadProcessingState.Processing,
          "Ready" => UploadProcessingState.Ready,
          "Failed" => UploadProcessingState.Failed,
          _ => null,
        };
        if (state is null)
        {
          return null;
        }

        string? error = root.TryGetProperty("error", out JsonElement errorElement) && errorElement.ValueKind == JsonValueKind.String
          ? Shorten(errorElement.GetString())
          : null;
        return new UploadStatus(state.Value, error);
      }
    }
    catch (JsonException)
    {
      return null;
    }
  }

  /// <summary>Returns the sentence shown for a failed status code.</summary>
  /// <param name="statusCode">The API's status code.</param>
  /// <param name="body">The response body; used for 400, whose text comes from the server.</param>
  public static string DescribeError(HttpStatusCode statusCode, string? body) => statusCode switch
  {
    HttpStatusCode.Unauthorized => "Sign in again: the API didn't accept your sign-in.",
    HttpStatusCode.Forbidden => "Your account has no access to Scrinium documents.",
    HttpStatusCode.NotFound => "Not found.",
    HttpStatusCode.BadRequest when ReadServerMessage(body) is { } message => message,

    // The API says why, e.g. why an upload can't be retried (UI-20).
    HttpStatusCode.Conflict when ReadServerMessage(body) is { } message => message,
    _ => string.Format(CultureInfo.InvariantCulture, "The API answered with an error ({0}).", (int)statusCode),
  };

  private static async Task ThrowIfFailedAsync(HttpResponseMessage response, CancellationToken ct)
  {
    if (response.IsSuccessStatusCode)
    {
      return;
    }

    string body = await response.Content.ReadAsStringAsync(ct);
    throw new ScriniumApiException(DescribeError(response.StatusCode, body), response.StatusCode);
  }

  private static async Task<T?> ReadJsonAsync<T>(HttpResponseMessage response, CancellationToken ct)
  {
    try
    {
      return await response.Content.ReadFromJsonAsync<T>(JsonSerializerOptions.Web, ct);
    }
    catch (JsonException ex)
    {
      throw new ScriniumApiException(UnreadableMessage, response.StatusCode, ex);
    }
  }

  // Reads the body, giving up as soon as it grows past the limit (a missing or wrong
  // Content-Length can't make the client buffer more than that).
  private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, RenditionLimits limits, CancellationToken ct)
  {
    using (Stream body = await response.Content.ReadAsStreamAsync(ct))
    using (MemoryStream buffer = new())
    {
      byte[] chunk = new byte[81920];
      int read;
      while ((read = await body.ReadAsync(chunk, ct)) > 0)
      {
        if (buffer.Length + read > limits.MaxBytes)
        {
          throw new ScriniumApiException(limits.TooLargeMessage, response.StatusCode);
        }

        buffer.Write(chunk, 0, read);
      }

      return buffer.ToArray();
    }
  }

  // A ProblemDetails "detail", a JSON string (Results.BadRequest("...")), or the plain body.
  private static string? ReadServerMessage(string? body)
  {
    if (string.IsNullOrWhiteSpace(body))
    {
      return null;
    }

    string message = body;
    try
    {
      using (JsonDocument document = JsonDocument.Parse(body))
      {
        JsonElement root = document.RootElement;
        if (root.ValueKind == JsonValueKind.String)
        {
          message = root.GetString() ?? string.Empty;
        }
        else if (root.ValueKind == JsonValueKind.Object
          && root.TryGetProperty("detail", out JsonElement detail)
          && detail.ValueKind == JsonValueKind.String)
        {
          message = detail.GetString() ?? string.Empty;
        }
      }
    }
    catch (JsonException)
    {
      // Plain text: shown as it is.
    }

    return Shorten(message);
  }

  // Trims a server sentence and cuts it to MaxServerMessageLength; null when nothing is left.
  private static string? Shorten(string? message)
  {
    string trimmed = message?.Trim() ?? string.Empty;
    if (trimmed.Length == 0)
    {
      return null;
    }

    return trimmed.Length <= MaxServerMessageLength ? trimmed : trimmed[..MaxServerMessageLength];
  }

  private static Guid? ReadGuid(JsonElement root, string name) =>
    root.TryGetProperty(name, out JsonElement value)
      && value.ValueKind == JsonValueKind.String
      && Guid.TryParse(value.GetString(), out Guid id)
        ? id
        : null;

  private static CancellationTokenSource CreateApiTimeout(CancellationToken ct)
  {
    CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeout.CancelAfter(ClientServiceCollectionExtensions.ApiTimeout);
    return timeout;
  }

  // Every key and value goes through Uri.EscapeDataString.
  // One parameter per value; each name and value is escaped by BuildQueryString.
  private static void AddFilterParameters(List<KeyValuePair<string, string>> parameters, SearchFilters filters)
  {
    parameters.AddRange(filters.DocumentNumbers.Select(n => new KeyValuePair<string, string>("documentNumber", n.ToString(CultureInfo.InvariantCulture))));
    parameters.AddRange(filters.ContentTypes.Select(t => new KeyValuePair<string, string>("contentType", t)));
    AddIfSet(parameters, "fileName", filters.FileName);
    parameters.AddRange(filters.AuthorNames.Select(a => new KeyValuePair<string, string>("authorName", a)));
    AddIfSet(parameters, "createdFrom", FormatDay(filters.CreatedFrom));
    AddIfSet(parameters, "createdTo", FormatDay(filters.CreatedTo));
    AddIfSet(parameters, "uploadedFrom", FormatDay(filters.UploadedFrom));
    AddIfSet(parameters, "uploadedTo", FormatDay(filters.UploadedTo));
    parameters.AddRange(filters.UploadedBy.Select(u => new KeyValuePair<string, string>("uploadedBy", u)));
    parameters.AddRange(filters.FileMeta.Select(p => new KeyValuePair<string, string>("fileMeta", string.Concat(p.Key, "=", p.Value))));
    parameters.AddRange(filters.DocumentTypeIds.Select(t => new KeyValuePair<string, string>("documentType", t.ToString())));
    AddIfSet(parameters, "documentType", filters.IncludeUntyped ? NoneValue : null);
    parameters.AddRange(filters.TagIds.Select(t => new KeyValuePair<string, string>("tag", t.ToString())));
    AddIfSet(parameters, "tag", filters.IncludeUntagged ? NoneValue : null);
    AddIfSet(parameters, "tagMode", filters.AllTags ? "all" : null);
    if (filters.RoutedToMe)
    {
      parameters.Add(new KeyValuePair<string, string>("routedToMe", "true"));
    }

    parameters.AddRange(filters.StatusIds.Select(s => new KeyValuePair<string, string>("status", s.ToString())));
    AddIfSet(parameters, "status", filters.IncludeNoStatus ? NoneValue : null);
    parameters.AddRange(filters.StatusCategories.Select(c => new KeyValuePair<string, string>("statusCategory", c)));
    parameters.AddRange(filters.AssignedTo.Select(a => new KeyValuePair<string, string>("assignedTo", a)));
    AddIfSet(parameters, "assignedTo", filters.IncludeUnassigned ? NoneValue : null);
    AddDays(parameters, "due", filters.Due);
    AddDays(parameters, "expires", filters.Expires);
    AddDays(parameters, "documentDate", filters.DocumentDate);
    AddExclusions(parameters, filters.Excluded);
  }

  private static void AddExclusions(List<KeyValuePair<string, string>> parameters, SearchExclusions excluded)
  {
    parameters.AddRange(excluded.ContentTypes.Select(t => new KeyValuePair<string, string>("excludeContentType", t)));
    parameters.AddRange(excluded.AuthorNames.Select(a => new KeyValuePair<string, string>("excludeAuthorName", a)));
    parameters.AddRange(excluded.UploadedBy.Select(u => new KeyValuePair<string, string>("excludeUploadedBy", u)));
    parameters.AddRange(excluded.DocumentTypeIds.Select(t => new KeyValuePair<string, string>("excludeDocumentType", t.ToString())));
    AddIfSet(parameters, "excludeDocumentType", excluded.Untyped ? NoneValue : null);
    parameters.AddRange(excluded.TagIds.Select(t => new KeyValuePair<string, string>("excludeTag", t.ToString())));
    AddIfSet(parameters, "excludeTag", excluded.Untagged ? NoneValue : null);
    parameters.AddRange(excluded.StatusIds.Select(s => new KeyValuePair<string, string>("excludeStatus", s.ToString())));
    AddIfSet(parameters, "excludeStatus", excluded.NoStatus ? NoneValue : null);
    parameters.AddRange(excluded.StatusCategories.Select(c => new KeyValuePair<string, string>("excludeStatusCategory", c)));
    parameters.AddRange(excluded.AssignedTo.Select(a => new KeyValuePair<string, string>("excludeAssignedTo", a)));
    AddIfSet(parameters, "excludeAssignedTo", excluded.Unassigned ? NoneValue : null);
  }

  private static void AddDays(List<KeyValuePair<string, string>> parameters, string name, DaySelection days)
  {
    AddIfSet(parameters, name, days.Choice);
    AddIfSet(parameters, name + "From", FormatDay(days.From));
    AddIfSet(parameters, name + "To", FormatDay(days.To));
  }

  private static void AddIfSet(List<KeyValuePair<string, string>> parameters, string name, string? value)
  {
    if (!string.IsNullOrWhiteSpace(value))
    {
      parameters.Add(new KeyValuePair<string, string>(name, value));
    }
  }

  private static string? FormatDay(DateOnly? day) =>
    day?.ToString(DayFormat, CultureInfo.InvariantCulture);

  private static string BuildQueryString(IReadOnlyList<KeyValuePair<string, string>> parameters)
  {
    StringBuilder builder = new();
    foreach (KeyValuePair<string, string> parameter in parameters)
    {
      builder.Append(builder.Length == 0 ? '?' : '&')
        .Append(Uri.EscapeDataString(parameter.Key))
        .Append('=')
        .Append(Uri.EscapeDataString(parameter.Value));
    }

    return builder.ToString();
  }

  private sealed record RetryAnswer(int Retried);

  private sealed record RemoveInstancesAnswer(int Removed);
}