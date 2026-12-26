using System.Globalization;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>
/// An ordered group of sheets that people treat as one document. The bundle has a stable id that
/// doesn't change when sheets move in or out of it. It holds the document number and the ACL: every
/// sheet of the bundle is visible to its tokens, or none is.
/// </summary>
public sealed class Bundle
{
  private Bundle() { }

  /// <summary>The bundle id.</summary>
  public Identity Id { get; private set; } = default!;

  /// <summary>The number people can say out loud ("document 10423"). Numbers are never reused.</summary>
  public long DocumentNumber { get; private set; }

  /// <summary>When the bundle was created.</summary>
  public DateTimeOffset CreatedAt { get; private set; }

  /// <summary>The principal whose upload created the bundle (for a promote, the promoted sheet's uploader).</summary>
  public Identity CreatedBy { get; private set; } = default!;

  /// <summary>When a sheet was last added to the bundle or moved in or out of it.</summary>
  public DateTimeOffset UpdatedAt { get; private set; }

  /// <summary>The title a person gave the bundle (TITLE-1, POC-5), or <c>null</c> when none was set.</summary>
  public string? Title { get; private set; }

  /// <summary>The bundle's document type (POC-5), or <c>null</c> when it has none.</summary>
  public Identity? DocumentTypeId { get; private set; }

  /// <summary>The bundle's status (WORK-1), or <c>null</c> when it has none. One of its type's statuses when it was set.</summary>
  public Identity? StatusId { get; private set; }

  /// <summary>When the status last changed (WORK-1), or <c>null</c> before the first change.</summary>
  public DateTimeOffset? StatusChangedAt { get; private set; }

  /// <summary>The user or group the bundle is assigned to (WORK-1), or <c>null</c>. Never changes who has access.</summary>
  public Identity? AssignedToId { get; private set; }

  /// <summary>The day the document is dated (WORK-1), or <c>null</c>. A plain day, never shifted by a time zone.</summary>
  public DateOnly? DocumentDate { get; private set; }

  /// <summary>The day someone must act by (WORK-1), or <c>null</c>.</summary>
  public DateOnly? DueDate { get; private set; }

  /// <summary>The last day the document is valid (WORK-1), or <c>null</c>.</summary>
  public DateOnly? ExpiresDate { get; private set; }

  /// <summary>
  /// The properties version (POC-5): starts at 1 and goes up with every change of <see cref="ChangeProperties"/>. Saves send the
  /// version they started from and are refused when it moved on (optimistic concurrency). Tags don't change it.
  /// </summary>
  public long PropertiesVersion { get; private set; } = 1;

  /// <summary>When a property (title, type, status, assignee or a date) last changed, or <c>null</c> before the first change.</summary>
  public DateTimeOffset? PropertiesChangedAt { get; private set; }

  /// <summary>Who last changed a property, or <c>null</c> before the first change.</summary>
  public Identity? PropertiesChangedBy { get; private set; }

  /// <summary>The ids of the bundle's tags. Not stored on the row; loaded by the repository from <c>BundleTags</c>.</summary>
  public IReadOnlyList<Identity> TagIds { get; private set; } = [];

  /// <summary>The principal tokens of the bundle's ACL rows, each once. Not stored on the row; loaded by the repository.</summary>
  public IReadOnlyList<string> AllowedAccessTokens { get; private set; } = [];

  /// <summary>The bundle's ACL entries with their levels. Not stored on the row; loaded by the repository.</summary>
  public IReadOnlyList<AccessEntry> AccessEntries { get; private set; } = [];

  /// <summary>Creates a bundle; <see cref="UpdatedAt"/> starts at <paramref name="createdAt"/>.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="id"/> or <paramref name="createdBy"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="documentNumber"/> is below 1.</exception>
  public static Bundle Create(Identity id, long documentNumber, DateTimeOffset createdAt, Identity createdBy)
  {
    ArgumentNullException.ThrowIfNull(id);
    ArgumentNullException.ThrowIfNull(createdBy);
    ArgumentOutOfRangeException.ThrowIfLessThan(documentNumber, 1);

    return new Bundle
    {
      Id = id,
      DocumentNumber = documentNumber,
      CreatedAt = createdAt,
      CreatedBy = createdBy,
      UpdatedAt = createdAt,
    };
  }

  /// <summary>Records that the bundle's sheets changed at <paramref name="at"/>.</summary>
  public void Touch(DateTimeOffset at)
  {
    UpdatedAt = at;
  }

  /// <summary>
  /// Sets the document type without counting it as a person's change (no version bump): for a bundle being
  /// created (an upload, a promotion) or test data. People change it through <see cref="ChangeProperties"/>.
  /// </summary>
  /// <param name="documentTypeId">The type, or <c>null</c>.</param>
  /// <param name="startingStatusId">The type's starting status (WORK-1), or <c>null</c> when it has none.</param>
  public void SetDocumentType(Identity? documentTypeId, Identity? startingStatusId = null)
  {
    DocumentTypeId = documentTypeId;
    StatusId = startingStatusId;
    StatusChangedAt = startingStatusId is null ? null : CreatedAt;
  }

  /// <summary>
  /// Applies a person's change to the properties: a field set to its current value is left out. When
  /// anything changed, bumps <see cref="PropertiesVersion"/> and records who and when. The caller has checked that the
  /// status belongs to the type and that the assignee exists.
  /// </summary>
  /// <returns>The fields that changed, with old and new values; empty when nothing changed.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="change"/> or <paramref name="by"/> is null.</exception>
  /// <exception cref="ArgumentException">The title breaks <see cref="Metadata.TitleRules"/>.</exception>
  public IReadOnlyList<PropertyChange> ChangeProperties(BundlePropertiesChange change, DateTimeOffset at, Identity by)
  {
    ArgumentNullException.ThrowIfNull(change);
    ArgumentNullException.ThrowIfNull(by);
    List<PropertyChange> changes = [];
    if (change.SetsTitle)
    {
      if (Metadata.TitleRules.Validate(change.Title) is { } error)
      {
        throw new ArgumentException(error, nameof(change));
      }

      string? title = Metadata.ListText.Normalize(change.Title);
      if (!string.Equals(title, Title, StringComparison.Ordinal))
      {
        changes.Add(new PropertyChange(PropertyChange.TitleField, Title, title));
        Title = title;
      }
    }

    if (change.SetsDocumentType && change.DocumentTypeId != DocumentTypeId)
    {
      changes.Add(new PropertyChange(PropertyChange.DocumentTypeField, DocumentTypeId?.ToString(), change.DocumentTypeId?.ToString()));
      DocumentTypeId = change.DocumentTypeId;
    }

    if (change.SetsStatus && change.StatusId != StatusId)
    {
      changes.Add(new PropertyChange(PropertyChange.StatusField, StatusId?.ToString(), change.StatusId?.ToString()));
      StatusId = change.StatusId;
      StatusChangedAt = at;
    }

    if (change.SetsAssignedTo && change.AssignedToId != AssignedToId)
    {
      changes.Add(new PropertyChange(PropertyChange.AssignedToField, AssignedToId?.ToString(), change.AssignedToId?.ToString()));
      AssignedToId = change.AssignedToId;
    }

    if (change.SetsDocumentDate && change.DocumentDate != DocumentDate)
    {
      changes.Add(new PropertyChange(PropertyChange.DocumentDateField, DayText(DocumentDate), DayText(change.DocumentDate)));
      DocumentDate = change.DocumentDate;
    }

    if (change.SetsDueDate && change.DueDate != DueDate)
    {
      changes.Add(new PropertyChange(PropertyChange.DueDateField, DayText(DueDate), DayText(change.DueDate)));
      DueDate = change.DueDate;
    }

    if (change.SetsExpiresDate && change.ExpiresDate != ExpiresDate)
    {
      changes.Add(new PropertyChange(PropertyChange.ExpiresDateField, DayText(ExpiresDate), DayText(change.ExpiresDate)));
      ExpiresDate = change.ExpiresDate;
    }

    if (changes.Count > 0)
    {
      PropertiesVersion++;
      PropertiesChangedAt = at;
      PropertiesChangedBy = by;
    }

    return changes;
  }

  private static string? DayText(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

  /// <summary>Sets the tag ids loaded from the bundle's <c>BundleTags</c> rows.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="tagIds"/> is null.</exception>
  public void SetTags(IEnumerable<Identity> tagIds)
  {
    ArgumentNullException.ThrowIfNull(tagIds);
    TagIds = tagIds.Distinct().ToList().AsReadOnly();
  }

  /// <summary>Sets the entries loaded from the bundle's ACL rows, and their tokens.</summary>
  /// <exception cref="ArgumentNullException"><paramref name="entries"/> is null.</exception>
  public void SetAccess(IEnumerable<AccessEntry> entries)
  {
    ArgumentNullException.ThrowIfNull(entries);
    AccessEntries = entries.ToList().AsReadOnly();
    AllowedAccessTokens = AccessEntries.Select(e => e.Token).Distinct(StringComparer.Ordinal).ToList().AsReadOnly();
  }
}