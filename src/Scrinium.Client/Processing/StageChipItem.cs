namespace Scrinium.Client.Processing;

/// <summary>A stage chip as a row shows it (UI-20).</summary>
/// <param name="Text">"Split", or "OCR 14/38" while it is the active stage.</param>
/// <param name="State">"pending", "active", "done", "failed" or "skipped".</param>
public sealed record StageChipItem(string Text, string State)
{
  /// <summary><c>true</c> when the stage is done.</summary>
  public bool IsDone => State == "done";

  /// <summary><c>true</c> when the upload is at this stage.</summary>
  public bool IsActive => State == "active";

  /// <summary><c>true</c> when the upload failed at this stage.</summary>
  public bool IsFailed => State == "failed";

  /// <summary><c>true</c> when the stage does not apply (a later upload of the same file).</summary>
  public bool IsSkipped => State == "skipped";
}