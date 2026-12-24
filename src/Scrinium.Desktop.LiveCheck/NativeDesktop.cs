using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;

namespace Scrinium.Desktop.LiveCheck;

/// <summary>
/// The real desktop for the real-window check (DOCK-1): the system mouse and screen captures (Windows,
/// as in the docking spike), and the memory of the app with the web view processes it started.
/// </summary>
public static partial class NativeDesktop
{
  private const uint LeftDown = 0x0002;
  private const uint LeftUp = 0x0004;
  private const uint RightDown = 0x0008;
  private const uint RightUp = 0x0010;
  private const uint KeyUp = 0x0002;
  private const byte EscapeKey = 0x1B;
  private const int SourceCopy = 0x00CC0020;
  private const int CaptureBlt = 0x40000000;
  private const int ProcessBasicInformationClass = 0;
  private const uint RootWindow = 2;

  /// <summary>Moves the system mouse pointer to <paramref name="point"/> (screen pixels).</summary>
  /// <exception cref="Win32Exception">Windows refused.</exception>
  [SupportedOSPlatform("windows")]
  public static void MoveMouse(PixelPoint point)
  {
    if (!SetCursorPos(point.X, point.Y))
    {
      throw new Win32Exception(Marshal.GetLastPInvokeError());
    }
  }

  /// <summary>Presses or releases the left mouse button where the pointer is.</summary>
  [SupportedOSPlatform("windows")]
  public static void LeftButton(bool down) => mouse_event(down ? LeftDown : LeftUp, 0, 0, 0, 0);

  /// <summary>Presses or releases the right mouse button where the pointer is (UI-19: a tab's menu).</summary>
  [SupportedOSPlatform("windows")]
  public static void RightButton(bool down) => mouse_event(down ? RightDown : RightUp, 0, 0, 0, 0);

  /// <summary>Presses and releases the system Escape key; the foreground window gets it.</summary>
  [SupportedOSPlatform("windows")]
  public static void PressEscape() => PressKey(EscapeKey);

  /// <summary>Presses and releases a system key (a virtual key code; a letter's is its capital); the window with the keyboard gets it.</summary>
  [SupportedOSPlatform("windows")]
  public static void PressKey(byte virtualKey)
  {
    keybd_event(virtualKey, 0, 0, 0);
    keybd_event(virtualKey, 0, KeyUp, 0);
  }

  /// <summary>The top-level window the screen shows at <paramref name="point"/> (screen pixels), or 0 (UI-38).</summary>
  [SupportedOSPlatform("windows")]
  public static nint WindowAt(PixelPoint point) => GetAncestor(WindowFromPoint(new NativePoint { X = point.X, Y = point.Y }), RootWindow);

  /// <summary>
  /// Captures <paramref name="area"/> of the screen as it is shown, native web views included, as
  /// 32-bit BGRA rows from the top.
  /// </summary>
  /// <exception cref="Win32Exception">The capture failed.</exception>
  [SupportedOSPlatform("windows")]
  public static byte[] CaptureScreen(PixelRect area)
  {
    nint screen = GetDC(0);
    nint memory = CreateCompatibleDC(screen);
    nint bitmap = CreateCompatibleBitmap(screen, area.Width, area.Height);
    try
    {
      nint old = SelectObject(memory, bitmap);
      bool copied = BitBlt(memory, 0, 0, area.Width, area.Height, screen, area.X, area.Y, SourceCopy | CaptureBlt);
      SelectObject(memory, old);
      if (!copied)
      {
        throw new Win32Exception(Marshal.GetLastPInvokeError());
      }

      BitmapInfoHeader header = new() { Size = 40, Width = area.Width, Height = -area.Height, Planes = 1, BitCount = 32 };
      byte[] pixels = new byte[area.Width * area.Height * 4];
      if (GetDIBits(memory, bitmap, 0, (uint)area.Height, pixels, ref header, 0) == 0)
      {
        throw new Win32Exception("GetDIBits copied no rows.");
      }

      return pixels;
    }
    finally
    {
      DeleteObject(bitmap);
      DeleteDC(memory);
      _ = ReleaseDC(0, screen);
    }
  }

  /// <summary>
  /// The working set of this process plus every process it started (on Windows the WebView2 browser,
  /// renderer and GPU processes; on Linux WebKitGTK's), in bytes.
  /// </summary>
  public static long AppWorkingSet()
  {
    List<ProcessLink> links = [];
    foreach (Process process in Process.GetProcesses())
    {
      using (process)
      {
        if (ParentOf(process) is int parent)
        {
          links.Add(new ProcessLink(process.Id, parent));
        }
      }
    }

    long total = 0;
    foreach (int id in ProcessTree.WithDescendants(links, Environment.ProcessId))
    {
      try
      {
        using (Process process = Process.GetProcessById(id))
        {
          total += process.WorkingSet64;
        }
      }
      catch (ArgumentException)
      {
        // The process ended since the snapshot.
      }
    }

    return total;
  }

  private static int? ParentOf(Process process)
  {
    try
    {
      if (OperatingSystem.IsWindows())
      {
        return NtQueryInformationProcess(process.Handle, ProcessBasicInformationClass, out ProcessBasicInformation info, Marshal.SizeOf<ProcessBasicInformation>(), out _) == 0
          ? (int)info.InheritedFromUniqueProcessId
          : null;
      }

      // /proc/<id>/stat: "<id> (<name>) <state> <parent> ...": the name may hold spaces and brackets.
      string stat = File.ReadAllText(Path.Combine("/proc", process.Id.ToString(CultureInfo.InvariantCulture), "stat"));
      string[] fields = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
      return int.Parse(fields[1], CultureInfo.InvariantCulture);
    }
    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
    {
      // A process this user can't open (system services) or one that has just ended: not the app's.
      return null;
    }
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct BitmapInfoHeader
  {
    public int Size;
    public int Width;
    public int Height;
    public short Planes;
    public short BitCount;
    public int Compression;
    public int SizeImage;
    public int XPelsPerMeter;
    public int YPelsPerMeter;
    public int ClrUsed;
    public int ClrImportant;
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct NativePoint
  {
    public int X;
    public int Y;
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct ProcessBasicInformation
  {
    public nint ExitStatus;
    public nint PebBaseAddress;
    public nint AffinityMask;
    public nint BasePriority;
    public nint UniqueProcessId;
    public nint InheritedFromUniqueProcessId;
  }

  [LibraryImport("user32.dll", SetLastError = true)]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static partial bool SetCursorPos(int x, int y);

  [LibraryImport("user32.dll")]
  private static partial void mouse_event(uint flags, int dx, int dy, uint data, nint extraInfo);

  [LibraryImport("user32.dll")]
  private static partial void keybd_event(byte virtualKey, byte scanCode, uint flags, nint extraInfo);

  [LibraryImport("user32.dll")]
  private static partial nint WindowFromPoint(NativePoint point);

  [LibraryImport("user32.dll")]
  private static partial nint GetAncestor(nint window, uint flags);

  [LibraryImport("user32.dll")]
  private static partial nint GetDC(nint window);

  [LibraryImport("user32.dll")]
  private static partial int ReleaseDC(nint window, nint dc);

  [LibraryImport("gdi32.dll")]
  private static partial nint CreateCompatibleDC(nint dc);

  [LibraryImport("gdi32.dll")]
  private static partial nint CreateCompatibleBitmap(nint dc, int width, int height);

  [LibraryImport("gdi32.dll")]
  private static partial nint SelectObject(nint dc, nint gdiObject);

  [LibraryImport("gdi32.dll", SetLastError = true)]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static partial bool BitBlt(nint destination, int x, int y, int width, int height, nint source, int sourceX, int sourceY, int operation);

  [LibraryImport("gdi32.dll")]
  private static partial int GetDIBits(nint dc, nint bitmap, uint start, uint lines, [Out] byte[] bits, ref BitmapInfoHeader info, uint usage);

  [LibraryImport("gdi32.dll")]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static partial bool DeleteObject(nint gdiObject);

  [LibraryImport("gdi32.dll")]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static partial bool DeleteDC(nint dc);

  [LibraryImport("ntdll.dll")]
  private static partial int NtQueryInformationProcess(nint process, int informationClass, out ProcessBasicInformation information, int length, out int returnLength);
}