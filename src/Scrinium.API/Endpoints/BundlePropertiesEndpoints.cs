using System.Globalization;
using System.Text.Json;
using Microsoft.Net.Http.Headers;
using Scrinium.Core.Access;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps the editing of a bundle's properties (POC-5), all needing Write on the bundle (a bundle the caller can't see
/// answers 404): <c>PATCH /api/bundles/{id}/properties</c> (title and type, checked against <c>If-Match</c>),
/// <c>PUT</c> and <c>DELETE /api/bundles/{id}/tags/{tagId}</c>, <c>GET /api/bundles/{id}/tags/addable</c>, and
/// <c>GET /api/bundles/{id}/tags/{tagId}/effect</c> (POC-5b: what adding or removing an Access tag changes).
/// </summary>
public static class BundlePropertiesEndpoints
{
  /// <summary>What <c>propertiesChangedBy</c> says when the caller made the last change.</summary>
  public const string YouName = "You";

  /// <summary>The 428 detail without <c>If-Match</c>.</summary>
  public const string IfMatchRequiredDetail = "Send If-Match with the properties version from the bundle's ETag.";

  /// <summary>The 400 detail for an <c>If-Match</c> that isn't one version.</summary>
  public const string BadIfMatchDetail = """If-Match must hold one properties version, as the bundle's ETag gives it, e.g. "3".""";

  /// <summary>The 400 detail for a body that isn't a JSON object with title and/or documentTypeId.</summary>
  public const string BadBodyDetail = "The body must be a JSON object with title (text or null) and/or documentTypeId (an id or null).";

  /// <summary>The 404 detail for an unknown tag.</summary>
  public const string TagNotFoundDetail = "The tag was not found.";

  /// <summary>The 400 detail for an <c>effect</c> request without <c>change=add</c> or <c>change=remove</c>.</summary>
  public const string BadChangeDetail = "change must be add or remove.";

  private const string TitleProperty = "title";
  private const string DocumentTypeIdProperty = "documentTypeId";

  /// <summary>Maps the endpoints.</summary>
  public static void MapBundlePropertiesEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapPatch("/api/bundles/{bundleId:guid}/properties", PatchAsync).RequireAuthorization();
    app.MapPut("/api/bundles/{bundleId:guid}/tags/{tagId:guid}", AddTagAsync).RequireAuthorization();
    app.MapDelete("/api/bundles/{bundleId:guid}/tags/{tagId:guid}", RemoveTagAsync).RequireAuthorization();
    app.MapGet("/api/bundles/{bundleId:guid}/tags/addable", AddableAsync).RequireAuthorization();
    app.MapGet("/api/bundles/{bundleId:guid}/tags/{tagId:guid}/effect", EffectAsync).RequireAuthorization();
  }

  /// <summary>Returns the <c>ETag</c> of a properties version: the number in quotes.</summary>
  public static string ETagOf(long version) => new EntityTagHeaderValue('"' + version.ToString(CultureInfo.InvariantCulture) + '"').ToString();

  /// <summary>Returns the inspector's view of a document type, or <c>null</c> without one (or when it was deleted).</summary>
  /// <exception cref="ArgumentNullException"><paramref name="documentTypes"/> is null.</exception>
  public static async Task<BundleDocumentTypeResponse?> DocumentTypeAsync(Identity? typeId, IDocumentTypeRepository documentTypes, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(documentTypes);
    return typeId is not null && await documentTypes.GetAsync(typeId, ct) is { } type
      ? new BundleDocumentTypeResponse(type.Id.Value, type.Name, type.IsArchived)
      : null;
  }

  /// <summary>Returns who changed the properties: <see cref="YouName"/> for the caller, else the display name, or <c>null</c>.</summary>
  /// <exception cref="ArgumentNullException">An argument other than <paramref name="changedBy"/> is null.</exception>
  public static async Task<string?> ChangedByAsync(Identity? changedBy, Identity callerId, IPrincipalRepository principals, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(callerId);
    ArgumentNullException.ThrowIfNull(principals);
    if (changedBy is null)
    {
      return null;
    }

    return changedBy == callerId ? YouName : (await principals.GetByIdsAsync([changedBy], ct)).SingleOrDefault()?.DisplayName;
  }

  private static async Task<IResult> PatchAsync(HttpContext context, ICurrentPrincipal caller, IBundlePropertiesService service, IDocumentTypeRepository documentTypes, IPrincipalRepository principals, Guid bundleId)
  {
    CancellationToken ct = context.RequestAborted;
    if (caller.Tokens.Count == 0)
    {
      return Results.Problem(DocumentEndpoints.NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    IList<EntityTagHeaderValue> ifMatch = context.Request.GetTypedHeaders().IfMatch;
    if (ifMatch.Count == 0)
    {
      return Results.Problem(IfMatchRequiredDetail, statusCode: StatusCodes.Status428PreconditionRequired);
    }

    if (ifMatch.Count != 1 || !TryReadVersion(ifMatch[0], out long expected))
    {
      return Results.Problem(BadIfMatchDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    BundlePropertiesChange? change = await ReadChangeAsync(context.Request, ct);
    if (change is null || change.IsEmpty)
    {
      return Results.Problem(BadBodyDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    BundleEditResult result = await service.UpdateAsync(Identity.FromGuid(bundleId), CallerOf(caller), expected, change, ct);
    switch (result.Status)
    {
      case BundleEditStatus.Ok:
      case BundleEditStatus.Conflict:
        BundleProperties properties = result.Properties ?? throw new InvalidOperationException("A save or conflict carries the properties.");
        context.Response.Headers.ETag = ETagOf(properties.Version);
        BundlePropertiesResponse body = await ToResponseAsync(properties, caller.PrincipalId, documentTypes, principals, ct);
        return result.Status == BundleEditStatus.Ok ? Results.Ok(body) : Results.Json(body, statusCode: StatusCodes.Status412PreconditionFailed);
      default:
        return Problem(result);
    }
  }

  private static Task<IResult> AddTagAsync(HttpContext context, ICurrentPrincipal caller, IBundlePropertiesService service, Guid bundleId, Guid tagId) =>
    ChangeTagAsync(context, caller, (bundle, who, tag, ct) => service.AddTagAsync(bundle, who, tag, ct), bundleId, tagId);

  // 200 with the caller's level afterwards and whether they may add the tag back (POC-5b): removing an Access tag
  // can hand the document on so that they lose Write, or no longer see it.
  private static async Task<IResult> RemoveTagAsync(HttpContext context, ICurrentPrincipal caller, IBundlePropertiesService service, IBundleRepository bundles, ITagRepository tags, IAccessTagRepository accessTags, Guid bundleId, Guid tagId)
  {
    CancellationToken ct = context.RequestAborted;
    if (caller.Tokens.Count == 0)
    {
      return Results.Problem(DocumentEndpoints.NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    Identity id = Identity.FromGuid(tagId);
    BundleEditResult result = await service.RemoveTagAsync(Identity.FromGuid(bundleId), CallerOf(caller), id, ct);
    if (result.Status != BundleEditStatus.Ok)
    {
      return Problem(result);
    }

    Bundle? after = (await bundles.GetByIdsAsync([Identity.FromGuid(bundleId)], ct)).SingleOrDefault();
    AccessLevel? level = after is null ? null : AccessDecision.LevelFor(after.AccessEntries, caller.Tokens);
    bool canUndo = false;
    if (level is not null && await tags.GetAsync(id, ct) is { IsArchived: false } tag)
    {
      AccessTagRule? rule = tag.IsAccess ? (await accessTags.GetRulesAsync([id], ct)).GetValueOrDefault(id) : null;
      canUndo = TagChangePolicy.Allows(tag, rule, TagChange.Add, level, caller.Tokens).Allowed;
    }

    return Results.Ok(new TagRemovedResponse(level is { } held ? AccessLevelNames.Of(held) : null, canUndo));
  }

  private static async Task<IResult> ChangeTagAsync(HttpContext context, ICurrentPrincipal caller, Func<Identity, AccessCaller, Identity, CancellationToken, Task<BundleEditResult>> change, Guid bundleId, Guid tagId)
  {
    if (caller.Tokens.Count == 0)
    {
      return Results.Problem(DocumentEndpoints.NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    BundleEditResult result = await change(Identity.FromGuid(bundleId), CallerOf(caller), Identity.FromGuid(tagId), context.RequestAborted);
    return result.Status == BundleEditStatus.Ok ? Results.NoContent() : Problem(result);
  }

  private static async Task<IResult> AddableAsync(HttpContext context, ICurrentPrincipal caller, IBundleRepository bundles, ITagRepository tags, IAccessTagRepository accessTags, Guid bundleId)
  {
    CancellationToken ct = context.RequestAborted;
    IReadOnlyList<string> tokens = caller.Tokens;
    if (tokens.Count == 0)
    {
      return Results.Problem(DocumentEndpoints.NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    Bundle? bundle = (await bundles.GetByIdsAsync([Identity.FromGuid(bundleId)], ct)).SingleOrDefault();
    AccessLevel? level = bundle is null ? null : AccessDecision.LevelFor(bundle.AccessEntries, tokens);
    if (bundle is null || level is null)
    {
      return Results.Problem(BundleEndpoints.BundleNotFoundDetail, statusCode: StatusCodes.Status404NotFound);
    }

    IReadOnlyList<Tag> active = await tags.ListAsync(includeArchived: false, ct);
    IReadOnlyDictionary<Identity, AccessTagRule> rules = await accessTags.GetRulesAsync(active.Where(t => t.IsAccess).Select(t => t.Id).ToList(), ct);
    List<Tag> allowed = active.Where(t => TagChangePolicy.Allows(t, rules.GetValueOrDefault(t.Id), TagChange.Add, level, tokens).Allowed).ToList();
    List<Tag> addable = allowed.Where(t => !bundle.TagIds.Contains(t.Id)).ToList();
    // Services have no tokens and were answered above, so Write decides (decision 11).
    bool canCreate = caller.Kind != PrincipalKind.Service && AccessDecision.Allows(level, AccessLevel.Write);
    string? reason = AddableTagsResponse.ReasonFor(active.Count, allowed.Count, addable.Count, canCreate);
    return Results.Ok(new AddableTagsResponse(addable.Select(TagResponse.From).ToList(), reason, canCreate));
  }

  private static async Task<IResult> EffectAsync(HttpContext context, ICurrentPrincipal caller, IBundleRepository bundles, ITagRepository tags, IAccessTagRepository accessTags, Guid bundleId, Guid tagId, string? change)
  {
    CancellationToken ct = context.RequestAborted;
    IReadOnlyList<string> tokens = caller.Tokens;
    if (tokens.Count == 0)
    {
      return Results.Problem(DocumentEndpoints.NoAccessTokensDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    TagChange? parsed = change?.Trim().ToUpperInvariant() switch
    {
      "ADD" => TagChange.Add,
      "REMOVE" => TagChange.Remove,
      _ => null,
    };
    if (parsed is not { } tagChange)
    {
      return Results.Problem(BadChangeDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    Bundle? bundle = (await bundles.GetByIdsAsync([Identity.FromGuid(bundleId)], ct)).SingleOrDefault();
    if (bundle is null || AccessDecision.LevelFor(bundle.AccessEntries, tokens) is null)
    {
      return Results.Problem(BundleEndpoints.BundleNotFoundDetail, statusCode: StatusCodes.Status404NotFound);
    }

    Identity id = Identity.FromGuid(tagId);
    if (await tags.GetAsync(id, ct) is not { } tag)
    {
      return Results.Problem(TagNotFoundDetail, statusCode: StatusCodes.Status404NotFound);
    }

    // A Tag grants nothing; an Access tag already on (or already off) changes nothing.
    bool applies = tag.IsAccess && bundle.TagIds.Contains(id) == (tagChange == TagChange.Remove);
    AccessTagRule? rule = applies ? (await accessTags.GetRulesAsync([id], ct)).GetValueOrDefault(id) : null;
    IReadOnlyList<AccessTagEffectLine> lines = rule is null ? [] : AccessTagEffect.Describe(rule, tagChange, bundle.AccessEntries, tokens);
    return Results.Ok(AccessTagEffectResponse.ForOne(lines));
  }

  private static AccessCaller CallerOf(ICurrentPrincipal caller) => new(caller.PrincipalId, caller.Tokens, ManageAny: false);

  private static IResult Problem(BundleEditResult result) => result.Status switch
  {
    BundleEditStatus.NotFound => Results.Problem(BundleEndpoints.BundleNotFoundDetail, statusCode: StatusCodes.Status404NotFound),
    BundleEditStatus.TagNotFound => Results.Problem(TagNotFoundDetail, statusCode: StatusCodes.Status404NotFound),
    BundleEditStatus.Forbidden => Results.Problem(result.Message ?? TagChangePolicy.ReadOnlyReason, statusCode: StatusCodes.Status403Forbidden),
    BundleEditStatus.Invalid => Results.Problem(result.Message, statusCode: StatusCodes.Status400BadRequest),
    _ => throw new ArgumentOutOfRangeException(nameof(result), result.Status, "Not a refusal."),
  };

  private static async Task<BundlePropertiesResponse> ToResponseAsync(BundleProperties properties, Identity callerId, IDocumentTypeRepository documentTypes, IPrincipalRepository principals, CancellationToken ct) =>
    new(
      properties.Version,
      properties.Title,
      await DocumentTypeAsync(properties.DocumentTypeId, documentTypes, ct),
      properties.ChangedAt,
      await ChangedByAsync(properties.ChangedBy, callerId, principals, ct));

  private static bool TryReadVersion(EntityTagHeaderValue etag, out long version)
  {
    version = 0;
    string value = etag.Tag.Value ?? string.Empty;
    return !etag.Equals(EntityTagHeaderValue.Any)
      && value.Length > 2
      && long.TryParse(value.AsSpan(1, value.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out version);
  }

  // Tells a field left out (unchanged) from one sent as null (cleared); null when the body is malformed.
  private static async Task<BundlePropertiesChange?> ReadChangeAsync(HttpRequest request, CancellationToken ct)
  {
    try
    {
      using (JsonDocument document = await JsonDocument.ParseAsync(request.Body, cancellationToken: ct))
      {
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
          return null;
        }

        bool setsTitle = TryGetProperty(root, TitleProperty, out JsonElement title);
        bool setsType = TryGetProperty(root, DocumentTypeIdProperty, out JsonElement type);
        if ((setsTitle && title.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
          || (setsType && type.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)))
        {
          return null;
        }

        Identity? typeId = null;
        if (setsType && type.ValueKind == JsonValueKind.String)
        {
          if (!Guid.TryParse(type.GetString(), out Guid parsed))
          {
            return null;
          }

          typeId = Identity.FromGuid(parsed);
        }

        return new BundlePropertiesChange(setsTitle, setsTitle ? title.GetString() : null, setsType, typeId);
      }
    }
    catch (JsonException)
    {
      return null;
    }
  }

  // Property names as the web serializer writes them, case ignored.
  private static bool TryGetProperty(JsonElement root, string name, out JsonElement value)
  {
    foreach (JsonProperty property in root.EnumerateObject())
    {
      if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
      {
        value = property.Value;
        return true;
      }
    }

    value = default;
    return false;
  }
}