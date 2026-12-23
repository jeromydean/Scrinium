namespace Scrinium.Client.Inspecting;

/// <summary>The inspector's tabs that are built (UI-14); Versions, Notes and History are planned parts.</summary>
public enum InspectorTab
{
  /// <summary>Document facts and file metadata.</summary>
  Details,

  /// <summary>The current page's text.</summary>
  Text,

  /// <summary>Who can see the document, as a summary.</summary>
  Access,
}