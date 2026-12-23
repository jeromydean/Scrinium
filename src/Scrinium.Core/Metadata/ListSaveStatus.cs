namespace Scrinium.Core.Metadata;

/// <summary>The outcome of a change to a list entry (POC-5).</summary>
public enum ListSaveStatus
{
  /// <summary>Saved, with its event.</summary>
  Saved,

  /// <summary>The change left every value as it was: nothing saved and no event.</summary>
  Unchanged,

  /// <summary>No entry has that id.</summary>
  NotFound,

  /// <summary>Another entry of the list has the same name, ignoring case (archived ones included).</summary>
  DuplicateName,

  /// <summary>Delete refused: documents use the entry. Archive it instead.</summary>
  InUse,
}