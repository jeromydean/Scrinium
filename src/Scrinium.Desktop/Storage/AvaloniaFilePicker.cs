using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Scrinium.Client.Uploads;

namespace Scrinium.Desktop.Storage;

/// <summary>
/// <see cref="IFilePicker"/> over Avalonia's file dialog (<see cref="TopLevel.StorageProvider"/>),
/// allowing several documents and images (see <see cref="UploadFileRules"/>).
/// </summary>
public sealed class AvaloniaFilePicker : IFilePicker
{
  /// <summary>The file types the dialog offers; the same as <see cref="UploadFileRules"/>.</summary>
  public static readonly FilePickerFileType DocumentFiles = new("Documents and Images")
  {
    Patterns = ["*.pdf", "*.doc", "*.docx", "*.rtf", "*.odt", "*.xls", "*.xlsx", "*.ods", "*.ppt", "*.pptx", "*.odp", "*.txt", "*.jpg", "*.jpeg", "*.png", "*.tif", "*.tiff"],
    MimeTypes = ["application/pdf", "application/msword", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "application/rtf", "application/vnd.oasis.opendocument.text", "application/vnd.ms-excel", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "application/vnd.oasis.opendocument.spreadsheet", "application/vnd.ms-powerpoint", "application/vnd.openxmlformats-officedocument.presentationml.presentation", "application/vnd.oasis.opendocument.presentation", "text/plain", "image/jpeg", "image/png", "image/tiff"],
    AppleUniformTypeIdentifiers = ["com.adobe.pdf", "public.word", "public.rtf", "public.text", "public.excel", "public.spreadsheet", "public.powerpoint", "public.presentation", "public.jpeg", "public.png", "public.tiff"],
  };

  private static readonly FilePickerOpenOptions Options = new()
  {
    Title = "Upload files",
    AllowMultiple = true,
    FileTypeFilter = [DocumentFiles],
  };

  private readonly Func<TopLevel?> _findOwner;

  /// <param name="findOwner">A function that returns the window that owns the dialog.</param>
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