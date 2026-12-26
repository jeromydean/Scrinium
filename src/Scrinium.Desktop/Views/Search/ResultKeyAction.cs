namespace Scrinium.Desktop.Views.Search;

/// <summary>What a key does in the results.</summary>
public enum ResultKeyAction
{
  /// <summary>The key does nothing of its own in the results.</summary>
  None,

  /// <summary>Open the focused result.</summary>
  Open,

  /// <summary>Open the focused result beside the search (UI-19).</summary>
  OpenBeside,

  /// <summary>Open the focused result in a window of its own (UI-31).</summary>
  OpenInNewWindow,

  /// <summary>Tick or untick the focused result (UI-26).</summary>
  Tick,

  /// <summary>Tick the range from the last ticked result to the focused one (UI-26).</summary>
  TickRange,

  /// <summary>Tick the loaded results (UI-31).</summary>
  TickAll,

  /// <summary>Clear the ticks (UI-31).</summary>
  ClearTicks,

  /// <summary>Tag the ticked results, or the focused one (UI-31).</summary>
  Tag,

  /// <summary>Add the last used tag again (UI-31).</summary>
  AddLastTag,

  /// <summary>Set the type of the ticked results, or the focused one (UI-31).</summary>
  SetType,

  /// <summary>Set the status of the ticked results, or the focused one (WORK-1).</summary>
  SetStatus,

  /// <summary>Undo the last tag, type or other change (UI-31).</summary>
  Undo,

  /// <summary>Close the filters, then the preview.</summary>
  Dismiss,
}