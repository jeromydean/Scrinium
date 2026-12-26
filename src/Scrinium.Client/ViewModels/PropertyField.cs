namespace Scrinium.Client.ViewModels;

/// <summary>A field of the inspector's properties that saves on its own (POC-5).</summary>
public enum PropertyField
{
  /// <summary>No field.</summary>
  None,

  /// <summary>The title.</summary>
  Title,

  /// <summary>The document type.</summary>
  DocumentType,

  /// <summary>The tags.</summary>
  Tags,

  /// <summary>The status (WORK-1).</summary>
  Status,

  /// <summary>The person or group it is assigned to (WORK-1).</summary>
  AssignedTo,

  /// <summary>The document date (WORK-1).</summary>
  DocumentDate,

  /// <summary>The due date (WORK-1).</summary>
  DueDate,

  /// <summary>The expiry date (WORK-1).</summary>
  ExpiresDate,
}