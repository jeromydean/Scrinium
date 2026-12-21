namespace Scrinium.Ingestion;

/// <summary>Settings of the out-of-process renderer (configuration section <see cref="SectionName"/>).</summary>
public sealed class RenderProcessOptions
{
  /// <summary>The configuration section.</summary>
  public const string SectionName = "Processing:Render";

  /// <summary>How long one <c>render</c> process may run before it is killed and the stage is retried.</summary>
  public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(2);
}