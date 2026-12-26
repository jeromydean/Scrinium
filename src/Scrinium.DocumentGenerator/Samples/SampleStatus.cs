namespace Scrinium.DocumentGenerator.Samples;

/// <summary>A document status of the sample set (WORK-1).</summary>
/// <param name="Name">Its name.</param>
/// <param name="Category">Its category, as the API names it: <c>new</c>, <c>in_progress</c>, <c>done</c> or <c>canceled</c>.</param>
public sealed record SampleStatus(string Name, string Category)
{
  /// <summary><c>true</c> when nothing is left to do.</summary>
  public bool IsClosed => Category is SampleWork.Done or SampleWork.Canceled;
}