namespace Scrinium.Client.ViewModels;

/// <summary>
/// A document's tab should go somewhere (<see cref="DocumentWorkspaceViewModel.PlacementRequested"/>,
/// UI-19). Raised before a newly opened document is added to the workspace, so its tab is created
/// where it belongs.
/// </summary>
/// <param name="document">The document.</param>
/// <param name="placement">Where its tab goes.</param>
/// <param name="activate">
/// <c>false</c> when the tab is shown in its pane without becoming the active tab (a result shown in
/// the beside pane as the preview, UI-19).
/// </param>
public sealed class DocumentPlacementEventArgs(DocumentViewModel document, DocumentPlacement placement, bool activate = true) : EventArgs
{
  /// <summary><c>false</c> when the tab is shown in its pane without becoming the active tab.</summary>
  public bool Activate { get; } = activate;

  /// <summary>The document.</summary>
  public DocumentViewModel Document { get; } = document;

  /// <summary>Where its tab goes.</summary>
  public DocumentPlacement Placement { get; } = placement;
}