using System.Globalization;
using System.Text;
using Microsoft.Extensions.Options;
using Scrinium.API.Authentication;
using Scrinium.Core.Access;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>
/// Maps the ACL endpoints (SEC-1): <c>GET</c> and <c>PUT /api/bundles/{id}/access</c> for people with Manage
/// on the bundle or <c>access.manage-any</c>, and the principal picker (<c>GET /api/principals</c>,
/// <c>POST /api/principals/groups</c>) for people with Manage on some bundle or <c>access.manage-any</c>.
/// Services get 403 on all of them.
/// </summary>
public static class AccessEndpoints
{
  /// <summary>The 404 detail for a bundle that doesn't exist or that the caller can't see.</summary>
  public const string BundleNotFoundDetail = "The bundle was not found.";

  /// <summary>The 403 detail when the caller sees the bundle but may not manage its access.</summary>
  public const string NotManagerDetail = "You need Manage on this document to see or change who has access.";

  /// <summary>The 403 detail for the picker without Manage anywhere.</summary>
  public const string NoPickerDetail = "You need Manage on a document to look up people and groups.";

  /// <summary>The 403 detail for services.</summary>
  public const string ServiceDetail = "Services can't see or change access.";

  /// <summary>The 400 detail for an entry without a principal or with an unknown level.</summary>
  public const string BadEntryDetail = "Each entry needs a principalId and a level of read, write, delete or manage.";

  /// <summary>The 400 detail for a principal that doesn't exist or isn't a user or group.</summary>
  public const string UnknownPrincipalDetail = "Every principalId must name an existing user or group.";

  /// <summary>The 400 detail for a principal listed twice, or listed and removed.</summary>
  public const string DuplicateDetail = "A principal can be listed once, and not both listed and removed.";

  /// <summary>The 409 detail for removing the last Manage entry.</summary>
  public const string LastManageDetail = "Someone must keep Manage on the document.";

  /// <summary>The 409 detail format for changing a row an Access tag gives; <c>{0}</c> is the tag's name.</summary>
  public const string FromTagDetailFormat = "This access comes from the tag '{0}'. Remove the tag '{0}' instead.";

  /// <summary>The 400 detail for bad picker parameters.</summary>
  public const string BadPickerDetail = "kinds must list user and/or group, and limit must be 1 to 50.";

  /// <summary>The 400 detail for a group registration without a known provider or a group id.</summary>
  public const string BadGroupDetail = "provider must name a configured provider (it may be left out when there is one), and groupId must be set.";

  private const int MaxPickerLimit = 50;

  private static readonly CompositeFormat FromTagDetail = CompositeFormat.Parse(FromTagDetailFormat);

  /// <summary>Maps the endpoints.</summary>
  public static void MapAccessEndpoints(this IEndpointRouteBuilder app)
  {
    app.MapGet("/api/bundles/{bundleId:guid}/access", GetAsync).RequireAuthorization();
    app.MapPut("/api/bundles/{bundleId:guid}/access", PutAsync).RequireAuthorization();
    app.MapGet("/api/principals", SearchPrincipalsAsync).RequireAuthorization();
    app.MapPost("/api/principals/groups", RegisterGroupAsync).RequireAuthorization();
  }

  private static async Task<IResult> GetAsync(HttpContext context, ICurrentPrincipal caller, IBundleAccessService access, IPrincipalRepository principals, ITagRepository tags, Guid bundleId)
  {
    if (caller.Kind == PrincipalKind.Service)
    {
      return Results.Problem(ServiceDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    BundleAccessResult result = await access.GetAsync(Identity.FromGuid(bundleId), CallerOf(caller), context.RequestAborted);
    return await ToResultAsync(result, principals, tags, context.RequestAborted);
  }

  private static async Task<IResult> PutAsync(HttpContext context, ICurrentPrincipal caller, IBundleAccessService access, IPrincipalRepository principals, ITagRepository tags, Guid bundleId, AccessUpdateRequest request)
  {
    CancellationToken ct = context.RequestAborted;
    if (caller.Kind == PrincipalKind.Service)
    {
      return Results.Problem(ServiceDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    List<(Guid Id, AccessLevel Level)> entries = [];
    foreach (AccessEntryRequest entry in request.Entries ?? [])
    {
      if (entry.PrincipalId is not { } id || AccessLevelNames.Parse(entry.Level) is not { } level)
      {
        return Results.Problem(BadEntryDetail, statusCode: StatusCodes.Status400BadRequest);
      }

      entries.Add((id, level));
    }

    // Tokens carry the principal's kind, so each id is looked up once.
    IReadOnlyList<Guid> removeIds = request.Remove ?? [];
    List<Identity> ids = entries.Select(e => Identity.FromGuid(e.Id)).Concat(removeIds.Select(Identity.FromGuid)).Distinct().ToList();
    Dictionary<Guid, Principal> known = (await principals.GetByIdsAsync(ids, ct)).ToDictionary(p => p.Id.Value);
    if (ids.Any(id => !known.ContainsKey(id.Value)))
    {
      return Results.Problem(UnknownPrincipalDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    List<AclEditRequestEntry> requested = entries
      .Select(e => new AclEditRequestEntry(PrincipalTokens.For(known[e.Id].Kind, known[e.Id].Id) ?? string.Empty, e.Level))
      .ToList();
    List<string> removed = removeIds.Select(id => PrincipalTokens.For(known[id].Kind, known[id].Id) ?? string.Empty).ToList();

    List<Identity> removedRows = (request.RemoveRows ?? []).Select(Identity.FromGuid).ToList();
    BundleAccessResult result = await access.ReplaceAsync(Identity.FromGuid(bundleId), CallerOf(caller), requested, removed, removedRows, ct);
    return await ToResultAsync(result, principals, tags, ct);
  }

  private static async Task<IResult> SearchPrincipalsAsync(HttpContext context, ICurrentPrincipal caller, IAclRepository acls, IPrincipalRepository principals, string? query, string? kinds, int? limit)
  {
    CancellationToken ct = context.RequestAborted;
    if (await PickerRefusalAsync(caller, acls, ct) is { } refusal)
    {
      return refusal;
    }

    List<PrincipalKind> wanted = [];
    foreach (string name in (kinds ?? "user,group").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
      if (AccessLevelNames.ParsePickerKind(name) is not { } kind)
      {
        return Results.Problem(BadPickerDetail, statusCode: StatusCodes.Status400BadRequest);
      }

      wanted.Add(kind);
    }

    int take = limit ?? 20;
    if (wanted.Count == 0 || take is < 1 or > MaxPickerLimit)
    {
      return Results.Problem(BadPickerDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    IReadOnlyList<Principal> found = await principals.SearchAsync(query, wanted.Distinct().ToList(), take, ct);
    return Results.Ok(found.Select(PrincipalResponse.From).ToList());
  }

  private static async Task<IResult> RegisterGroupAsync(HttpContext context, ICurrentPrincipal caller, IAclRepository acls, IPrincipalRepository principals, IOptions<ScriniumAuthenticationOptions> authentication, GroupRegistrationRequest request)
  {
    CancellationToken ct = context.RequestAborted;
    if (await PickerRefusalAsync(caller, acls, ct) is { } refusal)
    {
      return refusal;
    }

    // Without a provider name, the only configured provider (the desktop doesn't know provider names).
    List<IdentityProviderOptions> providers = authentication.Value.Providers;
    IdentityProviderOptions? provider = string.IsNullOrWhiteSpace(request.Provider)
      ? (providers.Count == 1 ? providers[0] : null)
      : providers.FirstOrDefault(p => string.Equals(p.Name, request.Provider.Trim(), StringComparison.OrdinalIgnoreCase));
    string? groupId = request.GroupId?.Trim();
    if (provider is null || string.IsNullOrEmpty(groupId) || groupId.Length > Principal.MaxExternalIdLength)
    {
      return Results.Problem(BadGroupDetail, statusCode: StatusCodes.Status400BadRequest);
    }

    string? displayName = string.IsNullOrWhiteSpace(request.DisplayName) ? null : request.DisplayName.Trim();
    if (displayName is { Length: > Principal.MaxDisplayNameLength })
    {
      displayName = displayName[..Principal.MaxDisplayNameLength];
    }

    Principal group = await principals.ResolveGroupAsync(provider.Issuer, groupId, displayName, ct);
    return Results.Ok(PrincipalResponse.From(group));
  }

  private static async Task<IResult?> PickerRefusalAsync(ICurrentPrincipal caller, IAclRepository acls, CancellationToken ct)
  {
    if (caller.Kind == PrincipalKind.Service)
    {
      return Results.Problem(ServiceDetail, statusCode: StatusCodes.Status403Forbidden);
    }

    bool allowed = caller.Permissions.Contains(Permissions.AccessManageAny) || await acls.HoldsManageAnywhereAsync(caller.Tokens.ToList(), ct);
    return allowed ? null : Results.Problem(NoPickerDetail, statusCode: StatusCodes.Status403Forbidden);
  }

  private static AccessCaller CallerOf(ICurrentPrincipal caller) =>
    new(caller.PrincipalId, caller.Tokens, caller.Permissions.Contains(Permissions.AccessManageAny));

  private static async Task<IResult> ToResultAsync(BundleAccessResult result, IPrincipalRepository principals, ITagRepository tags, CancellationToken ct)
  {
    if (result is { Status: BundleAccessStatus.Refused, EditError: AclEditError.FromTag })
    {
      Tag? tag = result.EditTagId is { } tagId ? await tags.GetAsync(tagId, ct) : null;
      string detail = string.Format(CultureInfo.InvariantCulture, FromTagDetail, tag?.Name ?? "?");
      return Results.Problem(detail, statusCode: StatusCodes.Status409Conflict);
    }

    switch (result.Status)
    {
      case BundleAccessStatus.NotFound:
        return Results.Problem(BundleNotFoundDetail, statusCode: StatusCodes.Status404NotFound);
      case BundleAccessStatus.Forbidden:
        return Results.Problem(NotManagerDetail, statusCode: StatusCodes.Status403Forbidden);
      case BundleAccessStatus.UnknownPrincipal:
        return Results.Problem(UnknownPrincipalDetail, statusCode: StatusCodes.Status400BadRequest);
      case BundleAccessStatus.Refused when result.EditError == AclEditError.LastManage:
        return Results.Problem(LastManageDetail, statusCode: StatusCodes.Status409Conflict);
      case BundleAccessStatus.Refused:
        return Results.Problem(DuplicateDetail, statusCode: StatusCodes.Status400BadRequest);
      default:
        break;
    }

    List<Identity> ids = [];
    foreach (Acl entry in result.Entries)
    {
      if (PrincipalTokens.TryParse(entry.PrincipalToken, out _, out Identity id))
      {
        ids.Add(id);
      }
    }

    Dictionary<Identity, Principal> names = (await principals.GetByIdsAsync(ids, ct)).ToDictionary(p => p.Id);
    List<Identity> tagIds = result.Entries.Select(e => e.SourceTagId).OfType<Identity>().Distinct().ToList();
    Dictionary<Identity, Tag> tagsById = (await tags.GetManyAsync(tagIds, ct)).ToDictionary(t => t.Id);
    List<AccessEntryResponse> entries = [];
    foreach (Acl entry in result.Entries)
    {
      Principal? principal = PrincipalTokens.TryParse(entry.PrincipalToken, out _, out Identity id) ? names.GetValueOrDefault(id) : null;
      Tag? tag = entry.SourceTagId is { } tagId ? tagsById.GetValueOrDefault(tagId) : null;
      if (AccessEntryResponse.From(entry, principal, tag) is { } response)
      {
        entries.Add(response);
      }
    }

    return Results.Ok(new BundleAccessResponse(entries));
  }
}