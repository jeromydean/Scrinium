using Scrinium.API.Authentication;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps the tag list (POC-5): <c>GET /api/tags</c> for any signed-in caller, <c>POST /api/tags</c> for any signed-in
/// person (decision 11: Tags are created while tagging), and <c>/api/admin/tags</c> for a Records manager
/// (<c>metadata.manage</c>): list with use counts, create, change, archive, restore and delete. Both create Tags only;
/// the admin endpoints see Tags only (an Access tag's id answers 404): Access administrators keep Access tags (POC-5b).
/// </summary>
public static class TagEndpoints
{
  /// <summary>The 403 detail when an Import service tries to create a tag (IMPORT-1).</summary>
  public const string ServiceCreateDetail = "Import services can't create tags.";

  /// <summary>Maps the endpoints.</summary>
  public static void MapTagEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/tags", ListAsync).RequireAuthorization();

    // It doesn't check Write on a document: the upload strip has none yet. A Tag nobody applies changes nothing,
    // and a Records manager can delete unused ones.
    app.MapPost("/api/tags", CreateByPersonAsync)
      .RequireAuthorization()
      .AddEndpointFilter(ListEndpointSupport.InvalidateNamesAfterWritesAsync);

    RouteGroupBuilder admin = app.MapGroup("/api/admin/tags").RequirePermission(Permissions.MetadataManage);

    // Search responses resolve names from ListNameCache; a change made here shows at once in this process.
    admin.AddEndpointFilter(ListEndpointSupport.InvalidateNamesAfterWritesAsync);
    admin.MapGet("", AdminListAsync);
    admin.MapGet("/{id:guid}", AdminGetAsync);
    admin.MapPost("", CreateAsync);
    admin.MapPatch("/{id:guid}", ChangeAsync);
    admin.MapPost("/{id:guid}/archive", ArchiveAsync);
    admin.MapPost("/{id:guid}/restore", RestoreAsync);
    admin.MapDelete("/{id:guid}", DeleteAsync);
  }

  private static async Task<IResult> ListAsync(HttpContext context, ITagRepository tags, bool? includeArchived)
  {
    IReadOnlyList<Tag> all = await tags.ListAsync(includeArchived == true, context.RequestAborted);
    return ListEndpointSupport.Cached(context, all.Select(TagResponse.From).ToList());
  }

  private static async Task<IResult> CreateByPersonAsync(HttpContext context, TagRequest request, ICurrentPrincipal caller, ITagRepository tags, IIdGenerator ids, TimeProvider time)
  {
    CancellationToken ct = context.RequestAborted;
    if (caller.Kind == PrincipalKind.Service)
    {
      return Results.Problem(ServiceCreateDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    (Tag? tag, IResult? refused) = Validate(request, caller, ids, time);
    if (tag is null)
    {
      return refused ?? ListEndpointSupport.BadRequest(TagRules.BadColorMessage);
    }

    ListSaveStatus status = await tags.AddAsync(tag, ct);
    if (status == ListSaveStatus.Saved)
    {
      return Results.Created("/api/tags/" + Uri.EscapeDataString(tag.Id.ToString()), TagResponse.From(tag));
    }

    if (status != ListSaveStatus.DuplicateName)
    {
      return ListEndpointSupport.Problem(status);
    }

    // The picker adds an active tag of that name instead, or says that it is archived.
    Tag? existing = (await tags.ListAsync(includeArchived: true, ct)).FirstOrDefault(t => t.NameKey == tag.NameKey);
    return existing is null
      ? ListEndpointSupport.Problem(status)
      : Results.Json(TagResponse.From(existing), statusCode: StatusCodes.Status409Conflict);
  }

  // A new tag from a create request, or the 400 for the first invalid value.
  private static (Tag? Tag, IResult? Refused) Validate(TagRequest request, ICurrentPrincipal caller, IIdGenerator ids, TimeProvider time)
  {
    string? error = TagRules.ValidateName(request.Name) ?? TagRules.ValidateDescription(request.Description);
    if (error is not null)
    {
      return (null, ListEndpointSupport.BadRequest(error));
    }

    if (!TagRules.TryParseColor(request.Color, out TagColor color))
    {
      return (null, ListEndpointSupport.BadRequest(TagRules.BadColorMessage));
    }

    return (Tag.Create(ids.NewId(), request.Name ?? string.Empty, color, request.Description, time.GetUtcNow(), caller.PrincipalId), null);
  }

  private static async Task<IResult> AdminListAsync(HttpContext context, ITagRepository tags, IPrincipalRepository principals, bool? includeArchived)
  {
    IReadOnlyList<Tag> all = await tags.ListAsync(includeArchived == true, context.RequestAborted);
    return Results.Ok(await ToAdminAsync(all.Where(t => t.Kind == TagKind.Tag).ToList(), tags, principals, context.RequestAborted));
  }

  private static async Task<IResult> AdminGetAsync(HttpContext context, ITagRepository tags, IPrincipalRepository principals, Guid id)
  {
    Tag? tag = await tags.GetAsync(Identity.FromGuid(id), context.RequestAborted);
    return tag is not { Kind: TagKind.Tag } ? ListEndpointSupport.Problem(ListSaveStatus.NotFound) : Results.Ok(await ToAdminAsync(tag, tags, principals, context.RequestAborted));
  }

  private static async Task<IResult> CreateAsync(HttpContext context, TagRequest request, ICurrentPrincipal caller, ITagRepository tags, IPrincipalRepository principals, IIdGenerator ids, TimeProvider time)
  {
    CancellationToken ct = context.RequestAborted;
    (Tag? created, IResult? refused) = Validate(request, caller, ids, time);
    if (created is not { } tag)
    {
      return refused ?? ListEndpointSupport.BadRequest(TagRules.BadColorMessage);
    }

    ListSaveStatus status = await tags.AddAsync(tag, ct);
    return status == ListSaveStatus.Saved
      ? Results.Created("/api/admin/tags/" + Uri.EscapeDataString(tag.Id.ToString()), await ToAdminAsync(tag, tags, principals, ct))
      : ListEndpointSupport.Problem(status);
  }

  private static async Task<IResult> ChangeAsync(HttpContext context, TagRequest request, ITagRepository tags, IPrincipalRepository principals, Guid id)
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

    return await SaveAsync(context, tags, principals, id, ListChangeAction.Changed, tag =>
      tag.Change(request.Name ?? tag.Name, color ?? tag.Color, request.Description ?? tag.Description));
  }

  private static Task<IResult> ArchiveAsync(HttpContext context, ITagRepository tags, IPrincipalRepository principals, TimeProvider time, Guid id) =>
    SaveAsync(context, tags, principals, id, ListChangeAction.Archived, tag => tag.Archive(time.GetUtcNow()));

  private static Task<IResult> RestoreAsync(HttpContext context, ITagRepository tags, IPrincipalRepository principals, Guid id) =>
    SaveAsync(context, tags, principals, id, ListChangeAction.Restored, tag => tag.Restore());

  private static async Task<IResult> DeleteAsync(HttpContext context, ITagRepository tags, Guid id)
  {
    Identity tagId = Identity.FromGuid(id);
    if (!await IsTagAsync(tags, tagId, context.RequestAborted))
    {
      return ListEndpointSupport.Problem(ListSaveStatus.NotFound);
    }

    ListSaveStatus status = await tags.DeleteAsync(tagId, context.RequestAborted);
    return status switch
    {
      ListSaveStatus.Saved => Results.NoContent(),
      ListSaveStatus.InUse => Results.Problem(ListEndpointSupport.InUseDetail((await tags.CountUsesAsync([tagId], context.RequestAborted)).GetValueOrDefault(tagId)), statusCode: StatusCodes.Status409Conflict),
      _ => ListEndpointSupport.Problem(status),
    };
  }

  private static async Task<IResult> SaveAsync(HttpContext context, ITagRepository tags, IPrincipalRepository principals, Guid id, ListChangeAction action, Action<Tag> change)
  {
    CancellationToken ct = context.RequestAborted;
    if (!await IsTagAsync(tags, Identity.FromGuid(id), ct))
    {
      return ListEndpointSupport.Problem(ListSaveStatus.NotFound);
    }

    (ListSaveStatus status, Tag? tag) = await tags.ChangeAsync(Identity.FromGuid(id), action, change, ct);
    return tag is not null && status is ListSaveStatus.Saved or ListSaveStatus.Unchanged
      ? Results.Ok(await ToAdminAsync(tag, tags, principals, ct))
      : ListEndpointSupport.Problem(status);
  }

  // The Records manager's endpoints see Tags only; an Access tag is as unknown to them as a missing one.
  private static async Task<bool> IsTagAsync(ITagRepository tags, Identity id, CancellationToken ct) =>
    await tags.GetAsync(id, ct) is { Kind: TagKind.Tag };

  private static async Task<AdminTagResponse> ToAdminAsync(Tag tag, ITagRepository tags, IPrincipalRepository principals, CancellationToken ct) =>
    (await ToAdminAsync([tag], tags, principals, ct))[0];

  private static async Task<List<AdminTagResponse>> ToAdminAsync(IReadOnlyList<Tag> all, ITagRepository tags, IPrincipalRepository principals, CancellationToken ct)
  {
    IReadOnlyDictionary<Identity, int> uses = await tags.CountUsesAsync(all.Select(t => t.Id).ToList(), ct);
    IReadOnlyDictionary<Identity, string> creators = await ListEndpointSupport.CreatorNamesAsync(all, principals, ct);
    return all.Select(t => AdminTagResponse.From(t, uses.GetValueOrDefault(t.Id), creators.GetValueOrDefault(t.CreatedBy))).ToList();
  }
}