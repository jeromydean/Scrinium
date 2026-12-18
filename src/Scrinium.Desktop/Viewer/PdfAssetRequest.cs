using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Scrinium.Desktop.Viewer;

/// <summary>
/// A request from <c>viewer.js</c> for one of pdf.js's optional files (a WebAssembly decoder, a
/// standard font or a CMap), sent as <c>asset:&lt;id&gt;:&lt;kind&gt;:&lt;filename&gt;</c>. The web
/// page shows untrusted PDFs, so the name is checked here and can only point at one file in one of
/// three folders under <c>Viewer/pdfjs/</c>.
/// </summary>
/// <param name="Id">The number <c>viewer.js</c> uses to match the answer to its request.</param>
/// <param name="Kind">pdf.js's kind: <c>cMapUrl</c>, <c>standardFontDataUrl</c> or <c>wasmUrl</c>.</param>
/// <param name="FileName">One plain file name inside the kind's folder.</param>
public sealed record PdfAssetRequest(int Id, string Kind, string FileName)
{
  /// <summary>The start of every asset message.</summary>
  public const string MessagePrefix = "asset:";

  /// <summary>The largest file sent to the page; no asset in the release is near it.</summary>
  public const long MaxBytes = 16 * 1024 * 1024;

  /// <summary>The folder under <c>Viewer/pdfjs/</c> that holds this kind's files.</summary>
  public string Folder => FolderOf(Kind) ?? throw new InvalidOperationException("Unknown kind " + Kind + ".");

  /// <summary>
  /// Reads an asset message. Returns <c>null</c> for anything that isn't a well-formed request for
  /// an allowed file: an unknown kind, a path instead of a file name, or the wrong extension.
  /// </summary>
  /// <param name="message">The message from the web page.</param>
  public static PdfAssetRequest? Parse(string? message)
  {
    if (!TryReadId(message, out int id))
    {
      return null;
    }

    string[] parts = message[MessagePrefix.Length..].Split(':', 3);
    if (parts.Length != 3)
    {
      return null;
    }

    string kind = parts[1];
    string fileName = parts[2];
    if (FolderOf(kind) is null || !IsPlainFileName(fileName) || !HasAllowedExtension(kind, fileName))
    {
      return null;
    }

    return new PdfAssetRequest(id, kind, fileName);
  }

  /// <summary>
  /// Reads only the id of an asset message, so a request that <see cref="Parse"/> refuses can still
  /// get a "failed" answer and pdf.js doesn't wait for it forever.
  /// </summary>
  /// <param name="message">The message from the web page.</param>
  /// <param name="id">The id, when the message starts with <c>asset:&lt;positive integer&gt;:</c>.</param>
  public static bool TryReadId([NotNullWhen(true)] string? message, out int id)
  {
    id = 0;
    if (message is null || !message.StartsWith(MessagePrefix, StringComparison.Ordinal))
    {
      return false;
    }

    string rest = message[MessagePrefix.Length..];
    int colon = rest.IndexOf(':', StringComparison.Ordinal);
    string idText = colon < 0 ? rest : rest[..colon];
    return int.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
  }

  /// <summary>The full path of the requested file under <paramref name="pdfJsDirectory"/>.</summary>
  /// <param name="pdfJsDirectory">The app's <c>Viewer/pdfjs</c> folder.</param>
  /// <exception cref="ArgumentNullException"><paramref name="pdfJsDirectory"/> is null.</exception>
  public string GetPath(string pdfJsDirectory)
  {
    ArgumentNullException.ThrowIfNull(pdfJsDirectory);
    return Path.Combine(pdfJsDirectory, Folder, FileName);
  }

  private static string? FolderOf(string kind) => kind switch
  {
    "cMapUrl" => "cmaps",
    "standardFontDataUrl" => "standard_fonts",
    "wasmUrl" => "wasm",
    _ => null,
  };

  private static bool HasAllowedExtension(string kind, string fileName)
  {
    string extension = Path.GetExtension(fileName);
    return kind switch
    {
      "cMapUrl" => extension == ".bcmap",
      "standardFontDataUrl" => extension is ".pfb" or ".ttf",
      "wasmUrl" => extension == ".wasm",
      _ => false,
    };
  }

  // Only letters, digits, '-', '_' and '.', not starting with '.', and no "..": that rules out
  // separators, drive letters, rooted paths and parent folders on every platform.
  private static bool IsPlainFileName(string fileName)
  {
    if (fileName.Length == 0 || fileName[0] == '.' || fileName.Contains("..", StringComparison.Ordinal))
    {
      return false;
    }

    foreach (char c in fileName)
    {
      if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.'))
      {
        return false;
      }
    }

    return Path.GetFileName(fileName) == fileName;
  }
}