using System.Text.Json;
using Scrinium.Core.Access;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Services;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps POC-5's bulk changes over selected search results: <c>POST /api/bundles/tags</c> (add and remove tags) and
/// <c>POST /api/bundles/document-type</c> (set or clear the type, without a version check: an explicit choice for
/// every selected document). Each document is changed in its own transaction through
/// <see cref="IBundlePropertiesService"/>, so one refusal doesn't block the rest, and each change writes the same
/// events as a single edit. A document the caller can't see answers <see cref="BulkOutcomes.NotFound"/>, never
/// <see cref="BulkOutcomes.Forbidden"/>. <c>POST /api/bundles/tags/effect</c> (POC-5b) says first what a tag change
/// would do to access. <c>POST /api/bundles/properties</c> (WORK-1) sets the status, assignee, dates and type.
/// </summary>
public static class BundleBulkEndpoints
{
  /// <summary>The most documents one request changes.</summary>
  public const int MaxBundles = 100;

  /// <summary>The 400 detail for a missing, empty or too long list of documents.</summary>
  public const string BadBundleIdsDetail = "Send 1 to 100 bundleIds.";

  /// <summary>The 400 detail for a tag change that adds and removes nothing, or adds and removes the same tag.</summary>
  public const string BadTagChangeDetail = "Send tags to add and/or remove; a tag can't be in both.";

  /// <summary>The 400 detail for an unknown tag.</summary>
  public const string UnknownTagDetail = "A tag doesn't exist.";

  /// <summary>The 400 detail for a body without a property to set, or with a malformed one.</summary>
  public const string BadPropertiesDetail = "Send bundleIds and any of documentTypeId, statusId, assignedToId (ids), documentDate, dueDate and expiresDate (yyyy-MM-dd); null clears a field.";

  /// <summary>Maps the endpoints.</summary>
  public static void MapBundleBulkEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapPost("/api/bundles/tags", ChangeTagsAsync).RequireAuthorization();
    app.MapPost("/api/bundles/document-type", SetDocumentTypeAsync).RequireAuthorization();
    app.MapPost("/api/bundles/properties", SetPropertiesAsync).RequireAuthorization();
    app.MapPost("/api/bundles/tags/effect", TagEffectAsync).RequireAuthorization();
  }

  private static async Task<IResult> ChangeTagsAsync(HttpContext context, BulkTagsRequest request, ICurrentPrincipal caller, IBundlePropertiesService service, ITagRepository tags)
  {
    CancellationToken ct = context.RequestAborted;
    if (caller.Tokens.Count == 0)
    {
      return Results.Problem(DocumentEndpoints.NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    List<Identity>? bundleIds = BundleIdsOf(request.BundleIds);
    if (bundleIds is null)
    {
      return Results.Problem(BadBundleIdsDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    List<Identity> add = (request.Add ?? []).Distinct().Select(Identity.FromGuid).ToList();
    List<Identity> remove = (request.Remove ?? []).Distinct().Select(Identity.FromGuid).ToList();
    if ((add.Count == 0 && remove.Count == 0) || add.Intersect(remove).Any())
    {
      return Results.Problem(BadTagChangeDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    IReadOnlyList<Tag> found = await tags.GetManyAsync(add.Concat(remove).ToList(), ct);
    if (found.Count != add.Count + remove.Count)
    {
      return Results.Problem(UnknownTagDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    if (found.Any(t => t.IsArchived && add.Contains(t.Id)))
    {
      return Results.Problem(BundlePropertiesService.ArchivedTagMessage, statusCode: StatusCodes.Status400BadRequest);
    }

    AccessCaller who = CallerOf(caller);
    List<BulkTagsItemResponse> results = [];
    foreach (Identity bundleId in bundleIds)
    {
      BundleTagsResult result = await service.ChangeTagsAsync(bundleId, who, add, remove, ct);
      results.Add(new BulkTagsItemResponse(
        bundleId.Value,
        OutcomeOf(result.Status, result.Changed),
        result.Added.Select(id => id.Value).ToList(),
        result.Removed.Select(id => id.Value).ToList(),
        ReasonOf(result.Status, result.Message)));
    }

    return Results.Ok(new BulkTagsResponse(results));
  }

  // What a bulk tag change would do to access (POC-5b), summed over the documents it would change: documents the caller
  // can't see, or on which the policy would refuse a change, are left out, as the change itself leaves them.
  private static async Task<IResult> TagEffectAsync(HttpContext context, BulkTagsRequest request, ICurrentPrincipal caller, IBundleRepository bundles, ITagRepository tags, IAccessTagRepository accessTags)
  {
    CancellationToken ct = context.RequestAborted;
    IReadOnlyList<string> tokens = caller.Tokens;
    if (tokens.Count == 0)
    {
      return Results.Problem(DocumentEndpoints.NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    List<Identity>? bundleIds = BundleIdsOf(request.BundleIds);
    if (bundleIds is null)
    {
      return Results.Problem(BadBundleIdsDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    List<Identity> add = (request.Add ?? []).Distinct().Select(Identity.FromGuid).ToList();
    List<Identity> remove = (request.Remove ?? []).Distinct().Select(Identity.FromGuid).ToList();
    if ((add.Count == 0 && remove.Count == 0) || add.Intersect(remove).Any())
    {
      return Results.Problem(BadTagChangeDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    Dictionary<Identity, Tag> found = (await tags.GetManyAsync(add.Concat(remove).ToList(), ct)).ToDictionary(t => t.Id);
    if (found.Count != add.Count + remove.Count)
    {
      return Results.Problem(UnknownTagDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    IReadOnlyDictionary<Identity, AccessTagRule> rules = await accessTags.GetRulesAsync(found.Values.Where(t => t.IsAccess).Select(t => t.Id).ToList(), ct);
    if (rules.Count == 0)
    {
      return Results.Ok(new AccessTagEffectResponse([]));
    }

    List<(Identity Id, TagChange Change)> requested = add.Select(id => (id, TagChange.Add)).Concat(remove.Select(id => (id, TagChange.Remove))).ToList();
    List<IReadOnlyList<AccessTagEffectLine>> perDocument = [];
    foreach (Bundle bundle in await bundles.GetByIdsAsync(bundleIds, ct))
    {
      AccessLevel? level = AccessDecision.LevelFor(bundle.AccessEntries, tokens);
      if (level is null || requested.Any(r => !TagChangePolicy.Allows(found[r.Id], rules.GetValueOrDefault(r.Id), r.Change, level, tokens).Allowed))
      {
        continue;
      }

      List<AccessTagChangeRequest> changes = requested
        .Where(r => rules.ContainsKey(r.Id) && bundle.TagIds.Contains(r.Id) == (r.Change == TagChange.Remove))
        .Select(r => new AccessTagChangeRequest(rules[r.Id], r.Change))
        .ToList();
      if (changes.Count > 0)
      {
        perDocument.Add(AccessTagEffect.Describe(changes, bundle.AccessEntries, tokens));
      }
    }

    return Results.Ok(AccessTagEffectResponse.ForMany(AccessTagEffect.Sum(perDocument)));
  }

  private static async Task<IResult> SetDocumentTypeAsync(HttpContext context, BulkDocumentTypeRequest request, ICurrentPrincipal caller, IBundlePropertiesService service, IDocumentTypeRepository documentTypes)
  {
    CancellationToken ct = context.RequestAborted;
    if (caller.Tokens.Count == 0)
    {
      return Results.Problem(DocumentEndpoints.NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    List<Identity>? bundleIds = BundleIdsOf(request.BundleIds);
    if (bundleIds is null)
    {
      return Results.Problem(BadBundleIdsDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    Identity? typeId = request.DocumentTypeId is { } id ? Identity.FromGuid(id) : null;
    if (typeId is not null && await documentTypes.GetAsync(typeId, ct) is not { IsArchived: false })
    {
      return Results.Problem(BundlePropertiesService.BadDocumentTypeMessage, statusCode: StatusCodes.Status400BadRequest);
    }

    AccessCaller who = CallerOf(caller);
    BundlePropertiesChange change = BundlePropertiesChange.OfDocumentType(typeId);
    List<BulkDocumentTypeItemResponse> results = [];
    foreach (Identity bundleId in bundleIds)
    {
      BundleEditResult result = await service.UpdateUncheckedAsync(bundleId, who, change, ct);
      string? previous = result.Changes.SingleOrDefault(c => c.Field == PropertyChange.DocumentTypeField)?.Old;

      // A status the type change left alone isn't among the changes: it is the one the document has now.
      string? previousStatus = !result.Changed
        ? null
        : result.Changes.SingleOrDefault(c => c.Field == PropertyChange.StatusField) is { } status ? status.Old : result.Properties?.StatusId?.ToString();
      results.Add(new BulkDocumentTypeItemResponse(
        bundleId.Value,
        OutcomeOf(result.Status, result.Changed),
        previous is null ? null : Guid.Parse(previous),
        previousStatus is null ? null : Guid.Parse(previousStatus),
        ReasonOf(result.Status, result.Message)));
    }

    return Results.Ok(new BulkDocumentTypeResponse(results));
  }

  // The same change for every document (WORK-1), each saved on its own: one whose type doesn't use the status is refused with
  // that reason. The title isn't accepted: no two documents want the same one.
  private static async Task<IResult> SetPropertiesAsync(HttpContext context, JsonElement body, ICurrentPrincipal caller, IBundlePropertiesService service, IDocumentTypeRepository documentTypes, IStatusRepository statuses, IPrincipalRepository principals)
  {
    CancellationToken ct = context.RequestAborted;
    if (caller.Tokens.Count == 0)
    {
      return Results.Problem(DocumentEndpoints.NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    BundlePropertiesChange? change = PropertiesChangeReader.Read(body);
    if (change is null || change.IsEmpty || change.SetsTitle)
    {
      return Results.Problem(BadPropertiesDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    List<Identity>? bundleIds = BundleIdsOf(ReadIds(body));
    if (bundleIds is null)
    {
      return Results.Problem(BadBundleIdsDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    if (change.DocumentTypeId is { } typeId && await documentTypes.GetAsync(typeId, ct) is not { IsArchived: false })
    {
      return Results.Problem(BundlePropertiesService.BadDocumentTypeMessage, statusCode: StatusCodes.Status400BadRequest);
    }

    if (change.StatusId is { } statusId && await statuses.GetAsync(statusId, ct) is null)
    {
      return Results.Problem(BundlePropertiesService.BadStatusMessage, statusCode: StatusCodes.Status400BadRequest);
    }

    Principal? assignee = change.AssignedToId is { } assigneeId ? (await principals.GetByIdsAsync([assigneeId], ct)).SingleOrDefault() : null;
    if (change.AssignedToId is not null && (assignee is null || !AssigneeAccess.CanBeAssigned(assignee.Kind)))
    {
      return Results.Problem(BundlePropertiesService.BadAssigneeMessage, statusCode: StatusCodes.Status400BadRequest);
    }

    IReadOnlyList<Identity> assigneeGroups = assignee is { Kind: PrincipalKind.User } ? await principals.GetGroupIdsAsync(assignee.Id, ct) : [];
    AccessCaller who = CallerOf(caller);
    List<BulkPropertiesItemResponse> results = [];
    int mayNotOpen = 0;
    foreach (Identity bundleId in bundleIds)
    {
      BundleEditResult result = await service.UpdateUncheckedAsync(bundleId, who, change, ct);
      results.Add(new BulkPropertiesItemResponse(
        bundleId.Value,
        OutcomeOf(result.Status, result.Changed),
        result.Changes.ToDictionary(c => PropertiesChangeReader.NameOf(c.Field), c => c.Old, StringComparer.Ordinal),
        ReasonOf(result.Status, result.Message)));
      if (assignee is not null && result is { Status: BundleEditStatus.Ok, Properties: { } saved } && !AssigneeAccess.MayOpen(saved.AccessTokens, assignee, assigneeGroups))
      {
        mayNotOpen++;
      }
    }

    return Results.Ok(new BulkPropertiesResponse(results, mayNotOpen));
  }

  // The body's bundleIds; null when they are missing or one isn't an id.
  private static List<Guid>? ReadIds(JsonElement body)
  {
    if (!PropertiesChangeReader.TryGetProperty(body, "bundleIds", out JsonElement ids) || ids.ValueKind != JsonValueKind.Array)
    {
      return null;
    }

    List<Guid> result = [];
    foreach (JsonElement item in ids.EnumerateArray())
    {
      if (item.ValueKind != JsonValueKind.String || !item.TryGetGuid(out Guid id))
      {
        return null;
      }

      result.Add(id);
    }

    return result;
  }

  // The documents, without repeats, in the order asked; null when there are none or too many.
  private static List<Identity>? BundleIdsOf(IReadOnlyList<Guid>? ids)
  {
    List<Identity> distinct = (ids ?? []).Distinct().Select(Identity.FromGuid).ToList();
    return distinct.Count is 0 or > MaxBundles ? null : distinct;
  }

  private static AccessCaller CallerOf(ICurrentPrincipal caller) => new(caller.PrincipalId, caller.Tokens, ManageAny: false);

  // A value refused after the request was checked (an entry archived or deleted meanwhile) counts as refused.
  private static string OutcomeOf(BundleEditStatus status, bool changed) => status switch
  {
    BundleEditStatus.Ok => changed ? BulkOutcomes.Changed : BulkOutcomes.Unchanged,
    BundleEditStatus.NotFound => BulkOutcomes.NotFound,
    _ => BulkOutcomes.Forbidden,
  };

  private static string? ReasonOf(BundleEditStatus status, string? message) => status switch
  {
    BundleEditStatus.Ok or BundleEditStatus.NotFound => null,
    BundleEditStatus.TagNotFound => UnknownTagDetail,
    _ => message ?? TagChangePolicy.ReadOnlyReason,
  };
}