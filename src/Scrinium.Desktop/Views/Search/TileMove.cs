namespace Scrinium.Desktop.Views.Search;

/// <summary>A key that moves the selection in the results grid (UI-30, <see cref="TileLayout.Move"/>).</summary>
public enum TileMove
{
  /// <summary>One tile to the left, within its row.</summary>
  Left,

  /// <summary>One tile to the right, within its row.</summary>
  Right,

  /// <summary>One row up, same column.</summary>
  Up,

  /// <summary>One row down, same column (the last tile when the next row is shorter).</summary>
  Down,

  /// <summary>The first tile.</summary>
  Home,

  /// <summary>The last tile.</summary>
  End,

  /// <summary>Up by the rows that fit on screen.</summary>
  PageUp,

  /// <summary>Down by the rows that fit on screen.</summary>
  PageDown,
}