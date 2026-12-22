using System.Globalization;

namespace Scrinium.Client.ViewModels;

/// <summary>One filter chip above the results: what a set filter does, removable with its ×.</summary>
/// <param name="Kind">The filter the chip stands for.</param>
/// <param name="Text">The chip's text, e.g. "File: PDF, DOCX".</param>
public sealed record SearchFilterChip(SearchFilterKind Kind, string Text)
{
  /// <summary>The × button's screen reader label, e.g. "Remove filter File: PDF".</summary>
  public string RemoveName => string.Format(CultureInfo.InvariantCulture, "Remove filter {0}", Text);
}