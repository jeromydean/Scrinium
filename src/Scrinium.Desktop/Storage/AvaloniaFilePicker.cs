using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Scrinium.Client.Uploads;

namespace Scrinium.Desktop.Storage;

/// <summary>
/// <see cref="IFilePicker"/> over Avalonia's file dialog (<see cref="TopLevel.StorageProvider"/>),
/// allowing several PDF, JPEG, PNG and TIFF files.
/// </summary>
public sealed class AvaloniaFilePicker : IFilePicker
{
  /// <summary>The file types the dialog offers; the same as <see cref="UploadFileRules"/>.</summary>
  public static readonly FilePickerFileType DocumentFiles = new("PDF, JPEG, PNG and TIFF")
  {
    Patterns = ["*.pdf", "*.jpg", "*.jpeg", "*.png", "*.tif", "*.tiff"],
    MimeTypes = ["application/pdf", "image/jpeg", "image/png", "image/tiff"],
    AppleUniformTypeIdentifiers = ["com.adobe.pdf", "public.jpeg", "public.png", "public.tiff"],
  };

  private static readonly FilePickerOpenOptions Options = new()
  {
    Title = "Upload files",
    AllowMultiple = true,
    FileTypeFilter = [DocumentFiles],
  };

  private readonly Func<TopLevel?> _findOwner;

  /// <param name="findOwner">Returns the window that owns the dialog, looked up when it opens.</param>
  public AvaloniaFilePicker(Func<TopLevel?> findOwner)
  {
    ArgumentNullException.ThrowIfNull(findOwner);
    _findOwner = findOwner;
  }

  public async Task<IReadOnlyList<IUploadSource>> PickFilesAsync(CancellationToken ct = default)
  {
    TopLevel? owner = _findOwner();
    if (owner is null)
    {
      return [];
    }

    // The dialog takes no CancellationToken; closing it is the cancel.
    IReadOnlyList<IStorageFile> files = await owner.StorageProvider.OpenFilePickerAsync(Options);
    return await StorageFileUploadSource.FromItemsAsync(files, ct);
  }
}