using Scrinium.Core.Interfaces;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.API.Endpoints;

/// <summary>Resolves a bundle's status and assignee (WORK-1) for the inspector and the answer of a save: names read fresh.</summary>
public static class BundleWorkResponses
{
  /// <summary>Returns the status, or <c>null</c> without one.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static async Task<BundleStatusResponse?> StatusAsync(BundleProperties properties, IStatusRepository statuses, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(properties);
    ArgumentNullException.ThrowIfNull(statuses);
    return properties.StatusId is { } id && await statuses.GetAsync(id, ct) is { } status
      ? new BundleStatusResponse(status.Id.Value, status.Name, StatusRules.CategoryName(status.Category), status.IsArchived, properties.StatusChangedAt)
      : null;
  }

  /// <summary>Returns the assignee, or <c>null</c> without one.</summary>
  /// <param name="properties">The bundle's properties.</param>
  /// <param name="callerId">The caller.</param>
  /// <param name="canWrite">Whether the caller has Write: only then may they know whether the assignee can open the document.</param>
  /// <param name="principals">Reads names and groups.</param>
  /// <param name="ct">Cancels the reads.</param>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static async Task<BundleAssigneeResponse?> AssigneeAsync(BundleProperties properties, Identity callerId, bool canWrite, IPrincipalRepository principals, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(properties);
    ArgumentNullException.ThrowIfNull(callerId);
    ArgumentNullException.ThrowIfNull(principals);
    if (properties.AssignedToId is not { } id || (await principals.GetByIdsAsync([id], ct)).SingleOrDefault() is not { } principal)
    {
      return null;
    }

    bool? mayOpen = canWrite ? await MayOpenAsync(properties.AccessTokens, principal, principals, ct) : null;
    return new BundleAssigneeResponse(principal.Id.Value, AccessLevelNames.Of(principal.Kind), NameOf(principal), principal.Id == callerId, mayOpen);
  }

  /// <summary>Whether <paramref name="principal"/> can open a document with <paramref name="accessTokens"/>, by its stored groups.</summary>
  /// <exception cref="ArgumentNullException">An argument is null.</exception>
  public static async Task<bool> MayOpenAsync(IReadOnlyList<string> accessTokens, Principal principal, IPrincipalRepository principals, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(principal);
    ArgumentNullException.ThrowIfNull(principals);
    IReadOnlyList<Identity> groups = principal.Kind == PrincipalKind.User ? await principals.GetGroupIdsAsync(principal.Id, ct) : [];
    return AssigneeAccess.MayOpen(accessTokens, principal, groups);
  }

  /// <summary>The name to show: the display name, or the provider's id when there is none.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="principal"/> is null.</exception>
  public static string NameOf(Principal principal)
  {
    ArgumentNullException.ThrowIfNull(principal);
    return string.IsNullOrWhiteSpace(principal.DisplayName) ? principal.ExternalId : principal.DisplayName;
  }
}