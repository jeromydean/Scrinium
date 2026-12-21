using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.ViewModels;
using Scrinium.Ingestion.Rendering;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// ING-1: the processing worker renders real pages. The run's 3-page synthetic PDF becomes 3 sheets
/// whose thumbnails show their own page: each one's centre is that page's background color, so they
/// differ from each other.
/// </summary>
public sealed class RealPagesCheck : ILiveCheck
{
  // JPEG and scaling move the colors a little.
  private const int Tolerance = 24;

  public string Name => "real-pages";

  public string Description => "the 3-page PDF became 3 sheets whose thumbnails each show their own page color";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    LiveSession.Expect(session.Upload.SheetCount == LiveUpload.PageCount, $"The {LiveUpload.PageCount}-page PDF became {LiveUpload.PageCount} sheets (got {session.Upload.SheetCount}).");
    ViewerViewModel viewer = session.ViewModel.Viewer;

    await session.OpenUploadAsync(ct);
    await session.WaitForAsync(() => viewer.Thumbnails.Count == LiveUpload.PageCount && viewer.Thumbnails.All(t => t.Image is not null || t.HasFailed), "every thumbnail to load", ct);
    LiveSession.Expect(viewer.Thumbnails.All(t => !t.HasFailed), "No thumbnail failed to load.");

    ItemsControl list = session.Find<ItemsControl>("ThumbnailList");
    List<(byte Red, byte Green, byte Blue)> centres = [];
    for (int i = 0; i < LiveUpload.PageCount; i++)
    {
      Bitmap bitmap = ShownBitmap(list, i);
      (byte red, byte green, byte blue, byte _) = PixelProbe.CenterColor(bitmap);
      (byte Red, byte Green, byte Blue) expected = SyntheticPdf.PageColors[i % SyntheticPdf.PageColors.Count];
      session.Note(string.Format(CultureInfo.InvariantCulture, "Page {0} thumbnail: {1}x{2}, centre RGB ({3}, {4}, {5}), page color ({6}, {7}, {8})", i + 1, bitmap.PixelSize.Width, bitmap.PixelSize.Height, red, green, blue, expected.Red, expected.Green, expected.Blue));
      LiveSession.Expect(bitmap.PixelSize.Height > bitmap.PixelSize.Width, $"Thumbnail {i + 1} is portrait, like an A4 page.");
      LiveSession.Expect(IsNear((red, green, blue), expected), $"Thumbnail {i + 1} shows page {i + 1}'s background color.");
      centres.Add((red, green, blue));
    }

    for (int i = 1; i < centres.Count; i++)
    {
      LiveSession.Expect(!IsNear(centres[i], centres[i - 1]), $"Thumbnails {i} and {i + 1} differ.");
    }

    session.SaveScreenshot("real-pages");
  }

  private static bool IsNear((byte Red, byte Green, byte Blue) actual, (byte Red, byte Green, byte Blue) expected) =>
    Math.Abs(actual.Red - expected.Red) <= Tolerance
    && Math.Abs(actual.Green - expected.Green) <= Tolerance
    && Math.Abs(actual.Blue - expected.Blue) <= Tolerance;

  private static Bitmap ShownBitmap(ItemsControl list, int index)
  {
    list.ScrollIntoView(index);
    Dispatcher.UIThread.RunJobs();
    Control container = list.ContainerFromIndex(index) ?? throw new LiveCheckFailedException($"Thumbnail {index + 1} is not shown.");
    return container.GetVisualDescendants().OfType<Image>().FirstOrDefault()?.Source as Bitmap
      ?? throw new LiveCheckFailedException($"Thumbnail {index + 1} shows no image.");
  }
}