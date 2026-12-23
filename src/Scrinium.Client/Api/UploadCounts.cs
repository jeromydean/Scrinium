namespace Scrinium.Client.Api;

/// <summary>How many uploads each tab of the Processing screen holds (UI-20).</summary>
public sealed record UploadCounts(int All, int InProgress, int Failed, int Mine);