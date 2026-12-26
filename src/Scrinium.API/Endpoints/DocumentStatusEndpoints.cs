using System.Globalization;
using Scrinium.API.Authentication;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps the shared status list (WORK-1): <c>GET /api/statuses</c> for any signed-in caller, and <c>/api/admin/statuses</c> for a
/// Records manager (<c>metadata.manage</c>): list with use counts, create, change, archive, restore and delete.
/// </summary>
public static class DocumentStatusEndpoints
{
  /// <summary>Maps the endpoints.</summary>
  public static void MapDocumentStatusEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/statuses", ListAsync).RequireAuthorization();

    RouteGroupBuilder admin = app.MapGroup("/api/admin/statuses").RequirePermission(Permissions.MetadataManage);

    // Searches resolve names and categories from ListNameCache; a change made here counts at once in this process.
    admin.AddEndpointFilter(ListEndpointSupport.InvalidateNamesAfterWritesAsync);
    admin.MapGet("", AdminListAsync);
    admin.MapGet("/{id:guid}", AdminGetAsync);
    admin.MapPost("", CreateAsync);
    admin.MapPatch("/{id:guid}", ChangeAsync);
    admin.MapPost("/{id:guid}/archive", ArchiveAsync);
    admin.MapPost("/{id:guid}/restore", RestoreAsync);
    admin.MapDelete("/{id:guid}", DeleteAsync);
  }

  /// <summary>Returns the 409 detail for a delete refused while documents have the status or types list it.</summary>
  public static string InUseDetail(int documents, int types)
  {
    List<string> users = [];
    if (documents > 0)
    {
      users.Add(string.Format(CultureInfo.InvariantCulture, documents == 1 ? "{0} document" : "{0} documents", documents));
    }

    if (types > 0)
    {
      users.Add(string.Format(CultureInfo.InvariantCulture, types == 1 ? "{0} document type" : "{0} document types", types));
    }

    return users.Count == 0 ? "Just taken into use; archive it instead." : "Used by " + string.Join(" and ", users) + "; archive it instead.";
  }

  private static async Task<IResult> ListAsync(HttpContext context, IStatusRepository statuses, bool? includeArchived)
  {
    IReadOnlyList<Status> all = await statuses.ListAsync(includeArchived == true, context.RequestAborted);
    return ListEndpointSupport.Cached(context, all.Select(StatusResponse.From).ToList());
  }

  private static async Task<IResult> AdminListAsync(HttpContext context, IStatusRepository statuses, IPrincipalRepository principals, bool? includeArchived)
  {
    IReadOnlyList<Status> all = await statuses.ListAsync(includeArchived == true, context.RequestAborted);
    return Results.Ok(await ToAdminAsync(all, statuses, principals, context.RequestAborted));
  }

  private static async Task<IResult> AdminGetAsync(HttpContext context, IStatusRepository statuses, IPrincipalRepository principals, Guid id)
  {
    Status? status = await statuses.GetAsync(Identity.FromGuid(id), context.RequestAborted);
    return status is null ? ListEndpointSupport.Problem(ListSaveStatus.NotFound) : Results.Ok(await ToAdminAsync(status, statuses, principals, context.RequestAborted));
  }

  private static async Task<IResult> CreateAsync(HttpContext context, StatusRequest request, ICurrentPrincipal caller, IStatusRepository statuses, IPrincipalRepository principals, IIdGenerator ids, TimeProvider time)
  {
    CancellationToken ct = context.RequestAborted;
    if ((StatusRules.ValidateName(request.Name) ?? StatusRules.ValidateDescription(request.Description)) is { } error)
    {
      return ListEndpointSupport.BadRequest(error);
    }

    if (!StatusRules.TryParseCategory(request.Category, out StatusCategory category))
    {
      return ListEndpointSupport.BadRequest(StatusRules.BadCategoryMessage);
    }

    if (await IsFullAsync(statuses, ct))
    {
      return Results.Problem(StatusRules.TooManyActiveMessage, statusCode: StatusCodes.Status409Conflict);
    }

    Status status = Status.Create(ids.NewId(), request.Name ?? string.Empty, category, request.Description, time.GetUtcNow(), caller.PrincipalId);
    ListSaveStatus saved = await statuses.AddAsync(status, ct);
    return saved == ListSaveStatus.Saved
      ? Results.Created("/api/admin/statuses/" + Uri.EscapeDataString(status.Id.ToString()), await ToAdminAsync(status, statuses, principals, ct))
      : ListEndpointSupport.Problem(saved);
  }

  private static async Task<IResult> ChangeAsync(HttpContext context, StatusRequest request, IStatusRepository statuses, IPrincipalRepository principals, Guid id)
  {
    string? error = (request.Name is null ? null : StatusRules.ValidateName(request.Name)) ?? StatusRules.ValidateDescription(request.Description);
    StatusCategory? category = null;
    if (error is null && request.Category is not null)
    {
      if (StatusRules.TryParseCategory(request.Category, out StatusCategory parsed))
      {
        category = parsed;
      }
      else
      {
        error = StatusRules.BadCategoryMessage;
      }
    }

    if (error is not null)
    {
      return ListEndpointSupport.BadRequest(error);
    }

    return await SaveAsync(context, statuses, principals, id, ListChangeAction.Changed, status =>
      status.Change(request.Name ?? status.Name, category ?? status.Category, request.Description ?? status.Description));
  }

  private static Task<IResult> ArchiveAsync(HttpContext context, IStatusRepository statuses, IPrincipalRepository principals, TimeProvider time, Guid id) =>
    SaveAsync(context, statuses, principals, id, ListChangeAction.Archived, status => status.Archive(time.GetUtcNow()));

  private static async Task<IResult> RestoreAsync(HttpContext context, IStatusRepository statuses, IPrincipalRepository principals, Guid id)
  {
    if (await statuses.GetAsync(Identity.FromGuid(id), context.RequestAborted) is { IsArchived: true } && await IsFullAsync(statuses, context.RequestAborted))
    {
      return Results.Problem(StatusRules.TooManyActiveMessage, statusCode: StatusCodes.Status409Conflict);
    }

    return await SaveAsync(context, statuses, principals, id, ListChangeAction.Restored, status => status.Restore());
  }

  private static async Task<IResult> DeleteAsync(HttpContext context, IStatusRepository statuses, Guid id)
  {
    CancellationToken ct = context.RequestAborted;
    Identity statusId = Identity.FromGuid(id);
    ListSaveStatus saved = await statuses.DeleteAsync(statusId, ct);
    return saved switch
    {
      ListSaveStatus.Saved => Results.NoContent(),
      ListSaveStatus.InUse => Results.Problem(
        InUseDetail((await statuses.CountUsesAsync([statusId], ct)).GetValueOrDefault(statusId), (await statuses.CountTypesAsync([statusId], ct)).GetValueOrDefault(statusId)),
        statusCode: StatusCodes.Status409Conflict),
      _ => ListEndpointSupport.Problem(saved),
    };
  }

  private static async Task<bool> IsFullAsync(IStatusRepository statuses, CancellationToken ct) =>
    (await statuses.ListAsync(includeArchived: false, ct)).Count >= StatusRules.MaxActive;

  private static async Task<IResult> SaveAsync(HttpContext context, IStatusRepository statuses, IPrincipalRepository principals, Guid id, ListChangeAction action, Action<Status> change)
  {
    CancellationToken ct = context.RequestAborted;
    (ListSaveStatus saved, Status? status) = await statuses.ChangeAsync(Identity.FromGuid(id), action, change, ct);
    return status is not null && saved is ListSaveStatus.Saved or ListSaveStatus.Unchanged
      ? Results.Ok(await ToAdminAsync(status, statuses, principals, ct))
      : ListEndpointSupport.Problem(saved);
  }

  private static async Task<AdminStatusResponse> ToAdminAsync(Status status, IStatusRepository statuses, IPrincipalRepository principals, CancellationToken ct) =>
    (await ToAdminAsync([status], statuses, principals, ct))[0];

  private static async Task<List<AdminStatusResponse>> ToAdminAsync(IReadOnlyList<Status> all, IStatusRepository statuses, IPrincipalRepository principals, CancellationToken ct)
  {
    List<Identity> ids = all.Select(s => s.Id).ToList();
    IReadOnlyDictionary<Identity, int> uses = await statuses.CountUsesAsync(ids, ct);
    IReadOnlyDictionary<Identity, int> types = await statuses.CountTypesAsync(ids, ct);
    IReadOnlyDictionary<Identity, string> creators = await ListEndpointSupport.CreatorNamesAsync(all, principals, ct);
    return all.Select(s => AdminStatusResponse.From(s, uses.GetValueOrDefault(s.Id), types.GetValueOrDefault(s.Id), creators.GetValueOrDefault(s.CreatedBy))).ToList();
  }
}