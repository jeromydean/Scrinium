namespace Scrinium.DocumentGenerator.Samples;

/// <summary>How a document's pages are laid out, which follows from its format.</summary>
public enum SampleLayout
{
  /// <summary>Pages of text lines (PDF, word processing, text, scans); table rows are tab-separated.</summary>
  Text,

  /// <summary>Spreadsheet sheets: every line is a row, tabs separate the cells.</summary>
  Sheet,

  /// <summary>Presentation slides: a few short lines each.</summary>
  Slides,
}