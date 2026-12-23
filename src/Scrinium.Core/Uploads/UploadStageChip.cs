namespace Scrinium.Core.Uploads;

/// <summary>One stage chip of an upload row: its name and where the upload stands there.</summary>
/// <param name="Name">One of the names in <see cref="UploadStageChips"/>.</param>
/// <param name="State">Where the upload stands.</param>
public sealed record UploadStageChip(string Name, UploadStageState State);