namespace Scrinium.Desktop.Concept.Controls;

/// <summary>The kind of synthetic page <see cref="MockPage"/> draws.</summary>
public enum PageKind
{
  /// <summary>A letter or contract: heading and paragraphs.</summary>
  Letter,

  /// <summary>An invoice: header, a line-item table and totals.</summary>
  Invoice,

  /// <summary>A scanned page: off-white, slightly skewed, softer text.</summary>
  Scan,

  /// <summary>A form: labelled boxes.</summary>
  Form,
}