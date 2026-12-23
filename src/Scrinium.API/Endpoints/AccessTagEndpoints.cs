using Scrinium.API.Authentication;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps the Access tag endpoints (POC-5b): <c>GET /api/access-tags</c> for any signed-in caller, and
/// <c>/api/admin/access-tags</c> for an Access administrator (<c>access-tags.manage</c>): list, create, change, replace
/// grants and delegation, archive, restore, delete while unused, the impact count and the routing map.
/// </summary>
public static class AccessTagEndpoints
{
  /// <summary>The 400 detail for a grant without a group or with a level other than read or write.</summary>
  public const string BadGrantDetail = "Each grant needs a groupId and a level of read or write.";

  /// <summary>The 400 detail for a principal that doesn't exist or isn't a group.</summary>
  public const string UnknownGroupDetail = "Every groupId must name an existing group.";

  /// <summary>Maps the endpoints.</summary>
  public static void MapAccessTagEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/access-tags", ListActiveAsync).RequireAuthorization();

    RouteGroupBuilder admin = app.MapGroup("/api/admin/access-tags").RequirePermission(Permissions.AccessTagsManage);

    // Search responses resolve tag names from ListNameCache; a change made here shows at once in this process.
    admin.AddEndpointFilter(ListEndpointSupport.InvalidateNamesAfterWritesAsync);
    admin.MapGet("", AdminListAsync);
    admin.MapGet("/routing-map", RoutingMapAsync);
    admin.MapGet("/{id:guid}", AdminGetAsync);
    admin.MapGet("/{id:guid}/impact", ImpactAsync);
    admin.MapPost("", CreateAsync);
    admin.MapPatch("/{id:guid}", ChangeAsync);
    admin.MapPut("/{id:guid}/grants", ReplaceGrantsAsync);
    admin.MapPut("/{id:guid}/delegates", ReplaceDelegatesAsync);
    admin.MapPost("/{id:guid}/archive", ArchiveAsync);
    admin.MapPost("/{id:guid}/restore", RestoreAsync);
    admin.MapDelete("/{id:guid}", DeleteAsync);
  }

  private static async Task<IResult> ListActiveAsync(HttpContext context, ICurrentPrincipal caller, IAccessTagRepository accessTags, IPrincipalRepository principals)
  {
    CancellationToken ct = context.RequestAborted;
    IReadOnlyList<AccessTagDefinition> all = await accessTags.ListAsync(includeArchived: false, ct);
    IReadOnlyDictionary<string, GroupNameResponse> groups = await GroupNamesAsync(all, principals, ct);
    HashSet<string> tokens = new(caller.Tokens, StringComparer.Ordinal);
    List<AccessTagResponse> items = all
      .Select(t => new AccessTagResponse(
        t.Tag.Id.Value,
        t.Tag.Name,
        TagRules.ColorName(t.Tag.Color),
        t.Tag.Description,
        GrantsOf(t, groups),
        t.Adders.Any(tokens.Contains),
        t.Removers.Any(tokens.Contains)))
      .ToList();
    return ListEndpointSupport.Cached(context, items);
  }

  private static async Task<IResult> AdminListAsync(HttpContext context, IAccessTagRepository accessTags, ITagRepository tags, IPrincipalRepository principals, bool? includeArchived)
  {
    IReadOnlyList<AccessTagDefinition> all = await accessTags.ListAsync(includeArchived == true, context.RequestAborted);
    return Results.Ok(await ToAdminAsync(all, accessTags, tags, principals, context.RequestAborted));
  }

  private static async Task<IResult> AdminGetAsync(HttpContext context, IAccessTagRepository accessTags, ITagRepository tags, IPrincipalRepository principals, Guid id)
  {
    AccessTagDefinition? tag = await accessTags.GetAsync(Identity.FromGuid(id), context.RequestAborted);
    return tag is null ? ListEndpointSupport.Problem(ListSaveStatus.NotFound) : Results.Ok((await ToAdminAsync([tag], accessTags, tags, principals, context.RequestAborted))[0]);
  }

  private static async Task<IResult> ImpactAsync(HttpContext context, IAccessTagRepository accessTags, ITagRepository tags, Guid id)
  {
    Identity tagId = Identity.FromGuid(id);
    if (await accessTags.GetAsync(tagId, context.RequestAborted) is null)
    {
      return ListEndpointSupport.Problem(ListSaveStatus.NotFound);
    }

    IReadOnlyDictionary<Identity, int> uses = await tags.CountUsesAsync([tagId], context.RequestAborted);
    return Results.Ok(new AccessTagImpactResponse(uses.GetValueOrDefault(tagId)));
  }

  private static async Task<IResult> RoutingMapAsync(HttpContext context, IAccessTagRepository accessTags, IPrincipalRepository principals)
  {
    CancellationToken ct = context.RequestAborted;
    IReadOnlyList<AccessTagDefinition> all = await accessTags.ListAsync(includeArchived: false, ct);
    IReadOnlyDictionary<string, GroupNameResponse> groups = await GroupNamesAsync(all, principals, ct);
    List<RoutingMapCellResponse> cells = [];
    foreach (AccessTagDefinition tag in all)
    {
      IEnumerable<string> named = tag.Grants.Select(g => g.GroupToken).Concat(tag.Adders).Concat(tag.Removers).Distinct(StringComparer.Ordinal);
      foreach (string token in named.Where(groups.ContainsKey))
      {
        AccessTagGrant? grant = tag.Grants.FirstOrDefault(g => g.GroupToken == token);
        cells.Add(new RoutingMapCellResponse(
          groups[token].Id,
          tag.Tag.Id.Value,
          tag.Adders.Contains(token),
          tag.Removers.Contains(token),
          grant is null ? null : AccessLevelNames.Of(grant.Level),
          grant?.KeepReadAfterHandOff == true));
      }
    }

    List<GroupNameResponse> rows = groups.Values.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Id).ToList();
    return Results.Ok(new RoutingMapResponse(rows, all.Select(t => TagResponse.From(t.Tag)).ToList(), cells));
  }

  private static async Task<IResult> CreateAsync(
    HttpContext context,
    AccessTagCreateRequest request,
    ICurrentPrincipal caller,
    IAccessTagRepository accessTags,
    ITagRepository tags,
    IPrincipalRepository principals,
    IIdGenerator ids,
    TimeProvider time)
  {
    CancellationToken ct = context.RequestAborted;
    string? error = TagRules.ValidateName(request.Name) ?? TagRules.ValidateDescription(request.Description);
    if (error is not null)
    {
      return ListEndpointSupport.BadRequest(error);
    }

    if (!TagRules.TryParseColor(request.Color, out TagColor color))
    {
      return ListEndpointSupport.BadRequest(TagRules.BadColorMessage);
    }

    (IReadOnlyList<AccessTagGrantSpec>? grants, IResult? badGrants) = await GrantsFromAsync(request.Grants, principals, ct);
    if (grants is null)
    {
      return badGrants ?? ListEndpointSupport.BadRequest(BadGrantDetail);
    }

    (AccessTagDelegation? delegation, IResult? badDelegation) = await DelegationFromAsync(request.AddedBy, request.RemovedBy, principals, ct);
    if (delegation is null)
    {
      return badDelegation ?? ListEndpointSupport.BadRequest(UnknownGroupDetail);
    }

    Tag tag = Tag.Create(ids.NewId(), request.Name ?? string.Empty, color, request.Description, time.GetUtcNow(), caller.PrincipalId, TagKind.Access);
    ListSaveStatus status = await accessTags.AddAsync(tag, grants, delegation, ct);
    if (status != ListSaveStatus.Saved)
    {
      return ListEndpointSupport.Problem(status);
    }

    AccessTagDefinition? created = await accessTags.GetAsync(tag.Id, ct);
    return created is null
      ? ListEndpointSupport.Problem(ListSaveStatus.NotFound)
      : Results.Created("/api/admin/access-tags/" + Uri.EscapeDataString(tag.Id.ToString()), (await ToAdminAsync([created], accessTags, tags, principals, ct))[0]);
  }

  private static async Task<IResult> ChangeAsync(HttpContext context, TagRequest request, IAccessTagRepository accessTags, ITagRepository tags, IPrincipalRepository principals, Guid id)
  {
    string? error = (request.Name is null ? null : TagRules.ValidateName(request.Name)) ?? TagRules.ValidateDescription(request.Description);
    if (error is not null)
    {
      return ListEndpointSupport.BadRequest(error);
    }

    TagColor? color = null;
    if (request.Color is not null)
    {
      if (!TagRules.TryParseColor(request.Color, out TagColor parsed))
      {
        return ListEndpointSupport.BadRequest(TagRules.BadColorMessage);
      }

      color = parsed;
    }

    return await SaveTagAsync(context, accessTags, tags, principals, id, ListChangeAction.Changed, tag =>
      tag.Change(request.Name ?? tag.Name, color ?? tag.Color, request.Description ?? tag.Description));
  }

  private static async Task<IResult> ReplaceGrantsAsync(HttpContext context, AccessTagGrantsRequest request, ICurrentPrincipal caller, IAccessTagRepository accessTags, ITagRepository tags, IPrincipalRepository principals, Guid id)
  {
    CancellationToken ct = context.RequestAborted;
    (IReadOnlyList<AccessTagGrantSpec>? grants, IResult? bad) = await GrantsFromAsync(request.Grants, principals, ct);
    if (grants is null)
    {
      return bad ?? ListEndpointSupport.BadRequest(BadGrantDetail);
    }

    (ListSaveStatus status, AccessTagDefinition? tag) = await accessTags.ReplaceGrantsAsync(Identity.FromGuid(id), grants, caller.PrincipalId, ct);
    return tag is null ? ListEndpointSupport.Problem(status) : Results.Ok((await ToAdminAsync([tag], accessTags, tags, principals, ct))[0]);
  }

  private static async Task<IResult> ReplaceDelegatesAsync(HttpContext context, AccessTagDelegatesRequest request, IAccessTagRepository accessTags, ITagRepository tags, IPrincipalRepository principals, Guid id)
  {
    CancellationToken ct = context.RequestAborted;
    (AccessTagDelegation? delegation, IResult? bad) = await DelegationFromAsync(request.AddedBy, request.RemovedBy, principals, ct);
    if (delegation is null)
    {
      return bad ?? ListEndpointSupport.BadRequest(UnknownGroupDetail);
    }

    (ListSaveStatus status, AccessTagDefinition? tag) = await accessTags.ReplaceDelegationAsync(Identity.FromGuid(id), delegation, ct);
    return tag is null ? ListEndpointSupport.Problem(status) : Results.Ok((await ToAdminAsync([tag], accessTags, tags, principals, ct))[0]);
  }

  private static Task<IResult> ArchiveAsync(HttpContext context, IAccessTagRepository accessTags, ITagRepository tags, IPrincipalRepository principals, TimeProvider time, Guid id) =>
    SaveTagAsync(context, accessTags, tags, principals, id, ListChangeAction.Archived, tag => tag.Archive(time.GetUtcNow()));

  private static Task<IResult> RestoreAsync(HttpContext context, IAccessTagRepository accessTags, ITagRepository tags, IPrincipalRepository principals, Guid id) =>
    SaveTagAsync(context, accessTags, tags, principals, id, ListChangeAction.Restored, tag => tag.Restore());

  private static async Task<IResult> DeleteAsync(HttpContext context, IAccessTagRepository accessTags, ITagRepository tags, Guid id)
  {
    CancellationToken ct = context.RequestAborted;
    Identity tagId = Identity.FromGuid(id);
    if (await accessTags.GetAsync(tagId, ct) is null)
    {
      return ListEndpointSupport.Problem(ListSaveStatus.NotFound);
    }

    ListSaveStatus status = await tags.DeleteAsync(tagId, ct);
    return status switch
    {
      ListSaveStatus.Saved => Results.NoContent(),
      ListSaveStatus.InUse => Results.Problem(ListEndpointSupport.InUseDetail((await tags.CountUsesAsync([tagId], ct)).GetValueOrDefault(tagId)), statusCode: StatusCodes.Status409Conflict),
      _ => ListEndpointSupport.Problem(status),
    };
  }

  // The tag's own values change through the tag list (TagDefinitionChanged); only an Access tag's id is accepted here.
  private static async Task<IResult> SaveTagAsync(HttpContext context, IAccessTagRepository accessTags, ITagRepository tags, IPrincipalRepository principals, Guid id, ListChangeAction action, Action<Tag> change)
  {
    CancellationToken ct = context.RequestAborted;
    Identity tagId = Identity.FromGuid(id);
    if (await accessTags.GetAsync(tagId, ct) is null)
    {
      return ListEndpointSupport.Problem(ListSaveStatus.NotFound);
    }

    (ListSaveStatus status, Tag? saved) = await tags.ChangeAsync(tagId, action, change, ct);
    if (saved is null || status is not (ListSaveStatus.Saved or ListSaveStatus.Unchanged))
    {
      return ListEndpointSupport.Problem(status);
    }

    AccessTagDefinition? tag = await accessTags.GetAsync(tagId, ct);
    return tag is null ? ListEndpointSupport.Problem(ListSaveStatus.NotFound) : Results.Ok((await ToAdminAsync([tag], accessTags, tags, principals, ct))[0]);
  }

  // The grants from a request, with each group checked to exist, or the 400 to answer.
  private static async Task<(IReadOnlyList<AccessTagGrantSpec>? Grants, IResult? Refused)> GrantsFromAsync(IReadOnlyList<AccessTagGrantRequest>? requested, IPrincipalRepository principals, CancellationToken ct)
  {
    List<(Guid GroupId, AccessLevel Level, bool KeepRead)> parsed = [];
    foreach (AccessTagGrantRequest grant in requested ?? [])
    {
      if (grant.GroupId is not { } groupId || AccessLevelNames.Parse(grant.Level) is not { } level || !AccessTagRules.IsGrantLevel(level))
      {
        return (null, ListEndpointSupport.BadRequest(BadGrantDetail));
      }

      parsed.Add((groupId, level, grant.KeepReadAfterHandOff));
    }

    if (!await AreGroupsAsync(parsed.Select(p => p.GroupId), principals, ct))
    {
      return (null, ListEndpointSupport.BadRequest(UnknownGroupDetail));
    }

    List<AccessTagGrantSpec> grants = parsed.Select(p => new AccessTagGrantSpec(PrincipalTokens.ForGroup(Identity.FromGuid(p.GroupId)), p.Level, p.KeepRead)).ToList();
    return AccessTagRules.ValidateGrants(grants) is { } error ? (null, ListEndpointSupport.BadRequest(error)) : (grants, null);
  }

  private static async Task<(AccessTagDelegation? Delegation, IResult? Refused)> DelegationFromAsync(IReadOnlyList<Guid>? addedBy, IReadOnlyList<Guid>? removedBy, IPrincipalRepository principals, CancellationToken ct)
  {
    IReadOnlyList<Guid> add = addedBy ?? [];
    IReadOnlyList<Guid> remove = removedBy ?? [];
    if (!await AreGroupsAsync(add.Concat(remove), principals, ct))
    {
      return (null, ListEndpointSupport.BadRequest(UnknownGroupDetail));
    }

    AccessTagDelegation delegation = new(
      add.Distinct().Select(g => PrincipalTokens.ForGroup(Identity.FromGuid(g))).ToList(),
      remove.Distinct().Select(g => PrincipalTokens.ForGroup(Identity.FromGuid(g))).ToList());
    return AccessTagRules.ValidateDelegation(delegation) is { } error ? (null, ListEndpointSupport.BadRequest(error)) : (delegation, null);
  }

  private static async Task<bool> AreGroupsAsync(IEnumerable<Guid> ids, IPrincipalRepository principals, CancellationToken ct)
  {
    List<Identity> wanted = ids.Distinct().Select(Identity.FromGuid).ToList();
    if (wanted.Count == 0)
    {
      return true;
    }

    IReadOnlyList<Principal> found = await principals.GetByIdsAsync(wanted, ct);
    return found.Count == wanted.Count && found.All(p => p.Kind == PrincipalKind.Group);
  }

  // Display names of every group the tags name, by token (a gone group is left out).
  private static async Task<IReadOnlyDictionary<string, GroupNameResponse>> GroupNamesAsync(IEnumerable<AccessTagDefinition> tags, IPrincipalRepository principals, CancellationToken ct)
  {
    List<Identity> ids = [];
    foreach (string token in tags.SelectMany(t => t.Grants.Select(g => g.GroupToken).Concat(t.Delegates.Select(d => d.GroupToken))).Distinct(StringComparer.Ordinal))
    {
      if (PrincipalTokens.TryParse(token, out PrincipalKind kind, out Identity id) && kind == PrincipalKind.Group)
      {
        ids.Add(id);
      }
    }

    IReadOnlyList<Principal> found = await principals.GetByIdsAsync(ids, ct);
    return found.ToDictionary(
      p => PrincipalTokens.ForGroup(p.Id),
      p => new GroupNameResponse(p.Id.Value, string.IsNullOrWhiteSpace(p.DisplayName) ? p.ExternalId : p.DisplayName),
      StringComparer.Ordinal);
  }

  private static List<AccessTagGrantResponse> GrantsOf(AccessTagDefinition tag, IReadOnlyDictionary<string, GroupNameResponse> groups) =>
    tag.Grants
      .Where(g => groups.ContainsKey(g.GroupToken))
      .Select(g => new AccessTagGrantResponse(groups[g.GroupToken].Id, groups[g.GroupToken].Name, AccessLevelNames.Of(g.Level), g.KeepReadAfterHandOff))
      .OrderBy(g => g.GroupName, StringComparer.OrdinalIgnoreCase)
      .ToList();

  private static List<GroupNameResponse> NamesOf(IEnumerable<string> tokens, IReadOnlyDictionary<string, GroupNameResponse> groups) =>
    tokens.Where(groups.ContainsKey).Select(t => groups[t]).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();

  private static async Task<List<AdminAccessTagResponse>> ToAdminAsync(IReadOnlyList<AccessTagDefinition> all, IAccessTagRepository accessTags, ITagRepository tags, IPrincipalRepository principals, CancellationToken ct)
  {
    IReadOnlyDictionary<Identity, int> uses = await tags.CountUsesAsync(all.Select(t => t.Tag.Id).ToList(), ct);
    IReadOnlyDictionary<Identity, int> pending = await accessTags.CountPendingAsync(all.Select(t => t.Tag.Id).ToList(), ct);
    IReadOnlyDictionary<Identity, string> creators = await ListEndpointSupport.CreatorNamesAsync(all.Select(t => t.Tag), principals, ct);
    IReadOnlyDictionary<string, GroupNameResponse> groups = await GroupNamesAsync(all, principals, ct);
    return all.Select(t => new AdminAccessTagResponse(
        t.Tag.Id.Value,
        t.Tag.Name,
        TagRules.ColorName(t.Tag.Color),
        t.Tag.Description,
        t.Tag.IsArchived,
        GrantsOf(t, groups),
        NamesOf(t.Adders, groups),
        NamesOf(t.Removers, groups),
        uses.GetValueOrDefault(t.Tag.Id),
        pending.GetValueOrDefault(t.Tag.Id),
        t.Tag.CreatedAt,
        creators.GetValueOrDefault(t.Tag.CreatedBy)))
      .ToList();
  }
}