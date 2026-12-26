using Scrinium.API.Authentication;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps the document type list (POC-5): <c>GET /api/document-types</c> for any signed-in caller, and <c>/api/admin/document-types</c> for a
/// Records manager (<c>metadata.manage</c>): list with use counts, create, change, archive, restore and delete.
/// </summary>
public static class DocumentTypeEndpoints
{
  /// <summary>The 400 detail for a status that is unknown, or archived and not on the type yet.</summary>
  public const string BadStatusDetail = "Every status must exist, and an archived one can't be added.";

  /// <summary>Maps the endpoints.</summary>
  public static void MapDocumentTypeEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/document-types", ListAsync).RequireAuthorization();

    RouteGroupBuilder admin = app.MapGroup("/api/admin/document-types").RequirePermission(Permissions.MetadataManage);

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

  private static async Task<IResult> ListAsync(HttpContext context, IDocumentTypeRepository types, bool? includeArchived)
  {
    IReadOnlyList<DocumentType> all = await types.ListAsync(includeArchived == true, context.RequestAborted);
    return ListEndpointSupport.Cached(context, all.Select(DocumentTypeResponse.From).ToList());
  }

  private static async Task<IResult> AdminListAsync(HttpContext context, IDocumentTypeRepository types, IPrincipalRepository principals, bool? includeArchived)
  {
    IReadOnlyList<DocumentType> all = await types.ListAsync(includeArchived == true, context.RequestAborted);
    return Results.Ok(await ToAdminAsync(all, types, principals, context.RequestAborted));
  }

  private static async Task<IResult> AdminGetAsync(HttpContext context, IDocumentTypeRepository types, IPrincipalRepository principals, Guid id)
  {
    DocumentType? type = await types.GetAsync(Identity.FromGuid(id), context.RequestAborted);
    return type is null ? ListEndpointSupport.Problem(ListSaveStatus.NotFound) : Results.Ok(await ToAdminAsync(type, types, principals, context.RequestAborted));
  }

  private static async Task<IResult> CreateAsync(HttpContext context, DocumentTypeRequest request, ICurrentPrincipal caller, IDocumentTypeRepository types, IStatusRepository statuses, IPrincipalRepository principals, IIdGenerator ids, TimeProvider time)
  {
    CancellationToken ct = context.RequestAborted;
    string? error = DocumentTypeRules.ValidateName(request.Name) ?? DocumentTypeRules.ValidateDescription(request.Description)
      ?? await CheckStatusesAsync(request.StatusIds, null, statuses, ct);
    if (error is not null)
    {
      return ListEndpointSupport.BadRequest(error);
    }

    DocumentType type = DocumentType.Create(ids.NewId(), request.Name ?? string.Empty, request.Description, time.GetUtcNow(), caller.PrincipalId);
    type.SetStatuses((request.StatusIds ?? []).Select(Identity.FromGuid));
    ListSaveStatus status = await types.AddAsync(type, ct);
    return status == ListSaveStatus.Saved
      ? Results.Created("/api/admin/document-types/" + Uri.EscapeDataString(type.Id.ToString()), await ToAdminAsync(type, types, principals, ct))
      : ListEndpointSupport.Problem(status);
  }

  private static async Task<IResult> ChangeAsync(HttpContext context, DocumentTypeRequest request, IDocumentTypeRepository types, IStatusRepository statuses, IPrincipalRepository principals, Guid id)
  {
    string? error = (request.Name is null ? null : DocumentTypeRules.ValidateName(request.Name)) ?? DocumentTypeRules.ValidateDescription(request.Description);
    if (error is null && request.StatusIds is not null)
    {
      error = await CheckStatusesAsync(request.StatusIds, await types.GetAsync(Identity.FromGuid(id), context.RequestAborted), statuses, context.RequestAborted);
    }

    if (error is not null)
    {
      return ListEndpointSupport.BadRequest(error);
    }

    return await SaveAsync(context, types, principals, id, ListChangeAction.Changed, type =>
    {
      type.Change(request.Name ?? type.Name, request.Description ?? type.Description);
      if (request.StatusIds is not null)
      {
        type.SetStatuses(request.StatusIds.Select(Identity.FromGuid));
      }
    });
  }

  // The list's rules, and that each status exists; an archived one may stay on the type but not be added.
  private static async Task<string?> CheckStatusesAsync(IReadOnlyList<Guid>? requested, DocumentType? type, IStatusRepository statuses, CancellationToken ct)
  {
    List<Identity> ids = (requested ?? []).Select(Identity.FromGuid).ToList();
    if (StatusRules.ValidateTypeStatuses(ids) is { } error)
    {
      return error;
    }

    IReadOnlyList<Status> found = await statuses.GetManyAsync(ids, ct);
    return found.Count != ids.Count || found.Any(s => s.IsArchived && type?.StatusIds.Contains(s.Id) != true) ? BadStatusDetail : null;
  }

  private static Task<IResult> ArchiveAsync(HttpContext context, IDocumentTypeRepository types, IPrincipalRepository principals, TimeProvider time, Guid id) =>
    SaveAsync(context, types, principals, id, ListChangeAction.Archived, type => type.Archive(time.GetUtcNow()));

  private static Task<IResult> RestoreAsync(HttpContext context, IDocumentTypeRepository types, IPrincipalRepository principals, Guid id) =>
    SaveAsync(context, types, principals, id, ListChangeAction.Restored, type => type.Restore());

  private static async Task<IResult> DeleteAsync(HttpContext context, IDocumentTypeRepository types, Guid id)
  {
    Identity typeId = Identity.FromGuid(id);
    ListSaveStatus status = await types.DeleteAsync(typeId, context.RequestAborted);
    return status switch
    {
      ListSaveStatus.Saved => Results.NoContent(),
      ListSaveStatus.InUse => Results.Problem(ListEndpointSupport.InUseDetail((await types.CountUsesAsync([typeId], context.RequestAborted)).GetValueOrDefault(typeId)), statusCode: StatusCodes.Status409Conflict),
      _ => ListEndpointSupport.Problem(status),
    };
  }

  private static async Task<IResult> SaveAsync(HttpContext context, IDocumentTypeRepository types, IPrincipalRepository principals, Guid id, ListChangeAction action, Action<DocumentType> change)
  {
    CancellationToken ct = context.RequestAborted;
    (ListSaveStatus status, DocumentType? type) = await types.ChangeAsync(Identity.FromGuid(id), action, change, ct);
    return type is not null && status is ListSaveStatus.Saved or ListSaveStatus.Unchanged
      ? Results.Ok(await ToAdminAsync(type, types, principals, ct))
      : ListEndpointSupport.Problem(status);
  }

  private static async Task<AdminDocumentTypeResponse> ToAdminAsync(DocumentType type, IDocumentTypeRepository types, IPrincipalRepository principals, CancellationToken ct) =>
    (await ToAdminAsync([type], types, principals, ct))[0];

  private static async Task<List<AdminDocumentTypeResponse>> ToAdminAsync(IReadOnlyList<DocumentType> all, IDocumentTypeRepository types, IPrincipalRepository principals, CancellationToken ct)
  {
    IReadOnlyDictionary<Identity, int> uses = await types.CountUsesAsync(all.Select(t => t.Id).ToList(), ct);
    IReadOnlyDictionary<Identity, string> creators = await ListEndpointSupport.CreatorNamesAsync(all, principals, ct);
    return all.Select(t => AdminDocumentTypeResponse.From(t, uses.GetValueOrDefault(t.Id), creators.GetValueOrDefault(t.CreatedBy))).ToList();
  }
}