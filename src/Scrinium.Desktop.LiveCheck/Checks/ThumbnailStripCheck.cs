using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Scrinium.Client.ViewModels;

namespace Scrinium.Desktop.LiveCheck.Checks;

/// <summary>
/// UI-1: the viewer's thumbnail strip shows every sheet's thumbnail from the server, highlights the
/// current page, jumps to a page on a click, and leaves the arrow keys working.
/// </summary>
public sealed class ThumbnailStripCheck : ILiveCheck
{
  public string Name => "thumbnails";

  public string Description => "every thumbnail loads from the server, a click jumps to its page, Left still flips";

  public async Task RunAsync(LiveSession session, CancellationToken ct)
  {
    ArgumentNullException.ThrowIfNull(session);
    int count = session.Upload.SheetCount;

    await session.OpenUploadAsync(ct);
    DocumentViewModel viewer = session.ActiveDocument;
    await session.WaitForAsync(() => viewer.Thumbnails.Count == count && viewer.Thumbnails.All(t => t.Image is not null || t.HasFailed), "every thumbnail to load", ct);
    LiveSession.Expect(viewer.Thumbnails.All(t => !t.HasFailed), "No thumbnail failed to load.");

    ItemsControl list = session.Find<ItemsControl>("ThumbnailList");
    LiveSession.Expect(list.ItemCount == count, $"The strip shows {count} thumbnail(s).");
    for (int i = 0; i < count; i++)
    {
      Bitmap bitmap = ShownBitmap(list, i);
      (byte red, byte green, byte blue, byte alpha) = PixelProbe.CenterColor(bitmap);
      session.Note(string.Format(CultureInfo.InvariantCulture, "Sheet {0} thumbnail: {1}x{2}, centre RGB ({3}, {4}, {5})", i + 1, bitmap.PixelSize.Width, bitmap.PixelSize.Height, red, green, blue));
      LiveSession.Expect(alpha == 255, $"Thumbnail {i + 1} is drawn (its centre is not transparent).");
      string number = (i + 1).ToString(CultureInfo.InvariantCulture);
      LiveSession.Expect(Number(list, i) == number, $"Thumbnail {i + 1} shows its page number '{number}'.");
      LiveSession.Expect(AutomationProperties.GetName(Button(list, i)) == viewer.Thumbnails[i].Label, $"Thumbnail {i + 1}'s accessible name is '{viewer.Thumbnails[i].Label}'.");
    }

    list.ScrollIntoView(0);
    LiveSession.Expect(IsHighlighted(list, 0), "The first thumbnail is highlighted when the viewer opens.");

    int last = count - 1;
    list.ScrollIntoView(last);
    session.Click(Button(list, last));
    await session.WaitForAsync(() => viewer.CurrentIndex == last && !viewer.IsLoading, "the last page after clicking its thumbnail", ct);
    LiveSession.Expect(session.ShownPage() == DocumentViewModel.DescribePage(last, count), "Clicking the last thumbnail shows the last page.");
    LiveSession.Expect(IsHighlighted(list, last), "The clicked thumbnail is highlighted.");
    LiveSession.Expect(session.Find<DockPanel>("ViewerPanel").IsFocused, "The viewer keeps the keyboard focus after the click.");
    session.SaveScreenshot("thumbnails");

    if (count > 1)
    {
      session.PressKey(Key.Left, PhysicalKey.ArrowLeft);
      await session.WaitForAsync(() => viewer.CurrentIndex == last - 1 && !viewer.IsLoading, "the previous sheet after Left", ct);
      LiveSession.Expect(IsHighlighted(list, last - 1), "Left moves the highlight to the previous thumbnail.");
    }
  }

  private static Control Container(ItemsControl list, int index)
  {
    list.ScrollIntoView(index);
    Dispatcher.UIThread.RunJobs();
    return list.ContainerFromIndex(index) ?? throw new LiveCheckFailedException($"Thumbnail {index + 1} is not shown.");
  }

  private static Button Button(ItemsControl list, int index) =>
    Container(list, index).GetVisualDescendants().OfType<Button>().FirstOrDefault()
    ?? throw new LiveCheckFailedException($"Thumbnail {index + 1} has no button.");

  private static Bitmap ShownBitmap(ItemsControl list, int index) =>
    Container(list, index).GetVisualDescendants().OfType<Image>().FirstOrDefault()?.Source as Bitmap
    ?? throw new LiveCheckFailedException($"Thumbnail {index + 1} shows no image.");

  // The page number under the thumbnail (UI-18): the first text, before the find mark's.
  private static string? Number(ItemsControl list, int index) =>
    Container(list, index).GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.IsVisible)?.Text;

  private static bool IsHighlighted(ItemsControl list, int index) =>
    Container(list, index).GetVisualDescendants().OfType<Border>().Any(b => b.Classes.Contains("thumbnailFrame") && b.Classes.Contains("current"));
}