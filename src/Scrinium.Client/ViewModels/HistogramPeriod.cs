namespace Scrinium.Client.ViewModels;

/// <summary>The period one bar of the uploads histogram covers (POC-6).</summary>
public enum HistogramPeriod
{
  /// <summary>One day.</summary>
  Day,

  /// <summary>One week, Monday to Sunday.</summary>
  Week,

  /// <summary>One calendar month.</summary>
  Month,
}