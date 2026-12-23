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
}