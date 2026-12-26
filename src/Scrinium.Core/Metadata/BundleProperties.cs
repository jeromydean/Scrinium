using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Metadata;

/// <summary>A bundle's properties as they are now (POC-5): what a save answers with, and a 412 carries.</summary>
/// <param name="Version">The properties version.</param>
/// <param name="Title">The stored title, or <c>null</c>.</param>
/// <param name="DocumentTypeId">The document type, or <c>null</c>.</param>
/// <param name="ChangedAt">When the title or type last changed, or <c>null</c>.</param>
/// <param name="ChangedBy">Who last changed them, or <c>null</c>.</param>
/// <param name="TagIds">The bundle's tags.</param>
public sealed record BundleProperties(long Version, string? Title, Identity? DocumentTypeId, DateTimeOffset? ChangedAt, Identity? ChangedBy, IReadOnlyList<Identity> TagIds)
{
  /// <summary>The status (WORK-1), or <c>null</c>.</summary>
  public Identity? StatusId { get; init; }

  /// <summary>When the status last changed, or <c>null</c>.</summary>
  public DateTimeOffset? StatusChangedAt { get; init; }

  /// <summary>The user or group it is assigned to (WORK-1), or <c>null</c>.</summary>
  public Identity? AssignedToId { get; init; }

  /// <summary>The document date (WORK-1), or <c>null</c>.</summary>
  public DateOnly? DocumentDate { get; init; }

  /// <summary>The due date (WORK-1), or <c>null</c>.</summary>
  public DateOnly? DueDate { get; init; }

  /// <summary>The expiry date (WORK-1), or <c>null</c>.</summary>
  public DateOnly? ExpiresDate { get; init; }

  /// <summary>The tokens of the bundle's access list, for telling whether the assignee can open it. Never sent.</summary>
  public IReadOnlyList<string> AccessTokens { get; init; } = [];

  /// <summary>Reads the properties of <paramref name="bundle"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is null.</exception>
  public static BundleProperties Of(Models.Bundle bundle)
  {
    ArgumentNullException.ThrowIfNull(bundle);
    return new BundleProperties(bundle.PropertiesVersion, bundle.Title, bundle.DocumentTypeId, bundle.PropertiesChangedAt, bundle.PropertiesChangedBy, bundle.TagIds)
    {
      StatusId = bundle.StatusId,
      StatusChangedAt = bundle.StatusChangedAt,
      AssignedToId = bundle.AssignedToId,
      DocumentDate = bundle.DocumentDate,
      DueDate = bundle.DueDate,
      ExpiresDate = bundle.ExpiresDate,
      AccessTokens = bundle.AllowedAccessTokens,
    };
  }
}