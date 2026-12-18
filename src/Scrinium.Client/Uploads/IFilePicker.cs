namespace Scrinium.Client.Uploads;

/// <summary>Lets the user choose files to upload. The desktop app shows its file dialog; tests mock it.</summary>
public interface IFilePicker
{
  /// <summary>Asks the user for one or more files.</summary>
  /// <returns>The chosen files; empty when the user cancels.</returns>
  Task<IReadOnlyList<IUploadSource>> PickFilesAsync(CancellationToken ct = default);
}