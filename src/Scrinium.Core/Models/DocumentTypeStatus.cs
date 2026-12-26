using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Models;

/// <summary>One status of a document type, with its place in the type's list (WORK-1).</summary>
public sealed class DocumentTypeStatus
{
  private DocumentTypeStatus()
  {
  }

  /// <summary>The document type.</summary>
  public Identity DocumentTypeId { get; private set; } = null!; // Set by Create and by EF Core.

  /// <summary>The status.</summary>
  public Identity StatusId { get; private set; } = null!; // Set by Create and by EF Core.

  /// <summary>The 0-based place in the type's list; the first is the starting status.</summary>
  public int Position { get; private set; }

  /// <summary>Creates a row.</summary>
  /// <exception cref="ArgumentNullException">An id is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="position"/> is negative.</exception>
  public static DocumentTypeStatus Create(Identity documentTypeId, Identity statusId, int position)
  {
    ArgumentNullException.ThrowIfNull(documentTypeId);
    ArgumentNullException.ThrowIfNull(statusId);
    ArgumentOutOfRangeException.ThrowIfNegative(position);
    return new DocumentTypeStatus { DocumentTypeId = documentTypeId, StatusId = statusId, Position = position };
  }

  /// <summary>Moves the status to another place in the type's list.</summary>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="position"/> is negative.</exception>
  public void MoveTo(int position)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(position);
    Position = position;
  }
}