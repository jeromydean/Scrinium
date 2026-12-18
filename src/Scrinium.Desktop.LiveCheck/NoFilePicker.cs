using Scrinium.Client.Uploads;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>A file picker that picks nothing: the live check uploads through the API client instead.</summary>
public sealed class NoFilePicker : IFilePicker
{
  public Task<IReadOnlyList<IUploadSource>> PickFilesAsync(CancellationToken ct = default) =>
    Task.FromResult<IReadOnlyList<IUploadSource>>([]);
}