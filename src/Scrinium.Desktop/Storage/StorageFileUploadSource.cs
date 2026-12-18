using Avalonia.Platform.Storage;
using Scrinium.Client.Uploads;

namespace Scrinium.Desktop.Storage;

/// <summary>An <see cref="IUploadSource"/> over a file from the file picker or a drop.</summary>
public sealed class StorageFileUploadSource : IUploadSource
{
  private readonly IStorageFile _file;

  private StorageFileUploadSource(IStorageFile file, long length)
  {
    _file = file;
    Length = length;
  }

  public string Name => _file.Name;

  public long Length { get; }

  public Task<Stream> OpenReadAsync(CancellationToken ct = default)
  {
    ct.ThrowIfCancellationRequested();
    return _file.OpenReadAsync();
  }

  /// <summary>
  /// Wraps <paramref name="file"/>. The size comes from its properties; when the platform reports
  /// none (or 0), it is read from the stream instead, and stays 0 only if that fails too.
  /// </summary>
  public static async Task<StorageFileUploadSource> CreateAsync(IStorageFile file, CancellationToken ct = default)
  {
    ArgumentNullException.ThrowIfNull(file);

    long length = 0;
    try
    {
      StorageItemProperties properties = await file.GetBasicPropertiesAsync();
      length = properties.Size is { } size ? (long)Math.Min(size, long.MaxValue) : 0;
    }
    catch (IOException)
    {
      // Fall back to the stream below.
    }
    catch (UnauthorizedAccessException)
    {
      // Fall back to the stream below.
    }

    ct.ThrowIfCancellationRequested();
    if (length == 0)
    {
      length = await ReadLengthAsync(file);
    }

    return new StorageFileUploadSource(file, length);
  }

  /// <summary>Wraps the files among <paramref name="items"/> in order; folders are skipped.</summary>
  public static async Task<IReadOnlyList<IUploadSource>> FromItemsAsync(IEnumerable<IStorageItem>? items, CancellationToken ct = default)
  {
    List<IUploadSource> sources = [];
    foreach (IStorageItem item in items ?? [])
    {
      if (item is IStorageFile file)
      {
        sources.Add(await CreateAsync(file, ct));
      }
    }

    return sources;
  }

  private static async Task<long> ReadLengthAsync(IStorageFile file)
  {
    try
    {
      using (Stream stream = await file.OpenReadAsync())
      {
        return stream.CanSeek ? stream.Length : 0;
      }
    }
    catch (IOException)
    {
      return 0;
    }
    catch (UnauthorizedAccessException)
    {
      return 0;
    }
  }
}