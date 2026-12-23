namespace Scrinium.Core.Models;

/// <summary>
/// The fixed palette of tag colours (POC-5): each has a light and a dark chip and text colour in the clients'
/// theme, chosen so every tag stays readable in both. Stored and sent by name, lower case.
/// </summary>
public enum TagColor
{
  /// <summary>Blue.</summary>
  Blue,

  /// <summary>Indigo.</summary>
  Indigo,

  /// <summary>Purple.</summary>
  Purple,

  /// <summary>Pink.</summary>
  Pink,

  /// <summary>Red.</summary>
  Red,

  /// <summary>Orange.</summary>
  Orange,

  /// <summary>Amber.</summary>
  Amber,

  /// <summary>Lime.</summary>
  Lime,

  /// <summary>Green.</summary>
  Green,

  /// <summary>Teal.</summary>
  Teal,

  /// <summary>Cyan.</summary>
  Cyan,

  /// <summary>Slate.</summary>
  Slate,
}