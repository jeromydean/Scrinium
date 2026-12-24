using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Scrinium.Desktop.Views;

/// <summary>
/// Takes Windows' own keyboard focus back from a document's page (UI-38). The page is a native web view, which keeps that
/// focus until the app's window asks for it. A click in the window does so, but moving the focus in code or in a popup
/// doesn't: a text box in Details then shows the caret while the letters go to the page.
/// </summary>
public static partial class NativeKeyboard
{
  /// <summary>
  /// Gives the keyboard to the window <paramref name="focused"/> is in, or that its popup was opened from, when a native
  /// control inside that window has it. Does nothing otherwise, or on another system.
  /// </summary>
  /// <param name="focused">The control that just got Avalonia's focus.</param>
  public static void TakeFromPage(Control focused)
  {
    ArgumentNullException.ThrowIfNull(focused);
    if (!OperatingSystem.IsWindows())
    {
      return;
    }

    TopLevel? owner = TopLevel.GetTopLevel(focused);
    while (owner is PopupRoot popup)
    {
      owner = popup.ParentTopLevel;
    }

    // IsChild: never from another window, whose user is typing there.
    if (owner?.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } window && IsChild(window.Handle, GetFocus()))
    {
      _ = SetFocus(window.Handle);
    }
  }

  [LibraryImport("user32.dll")]
  [SupportedOSPlatform("windows")]
  private static partial nint GetFocus();

  [LibraryImport("user32.dll")]
  [SupportedOSPlatform("windows")]
  private static partial nint SetFocus(nint window);

  [LibraryImport("user32.dll")]
  [SupportedOSPlatform("windows")]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static partial bool IsChild(nint parent, nint window);
}