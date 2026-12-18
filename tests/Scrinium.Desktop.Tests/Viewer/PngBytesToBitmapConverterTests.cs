using System.Globalization;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Scrinium.Desktop.Viewer;

namespace Scrinium.Desktop.Tests.Viewer;

public sealed class PngBytesToBitmapConverterTests
{
  [AvaloniaFact]
  public void Decode_RealPng_GivesABitmapOfItsSize()
  {
    byte[] png = TestImages.Png(Colors.SteelBlue, 30, 40);

    using (Bitmap? bitmap = PngBytesToBitmapConverter.Decode(png))
    {
      Assert.NotNull(bitmap);
      Assert.Equal(new PixelSize(30, 40), bitmap.PixelSize);
    }
  }

  [AvaloniaTheory]
  [InlineData(new byte[] { 1, 2, 3, 4, 5 })]
  [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0 })]
  [InlineData(new byte[0])]
  public void Decode_BytesThatAreNotAnImage_GivesNull(byte[] bytes)
  {
    Assert.Null(PngBytesToBitmapConverter.Decode(bytes));
  }

  [AvaloniaFact]
  public void Decode_Null_GivesNull()
  {
    Assert.Null(PngBytesToBitmapConverter.Decode(null));
  }

  [AvaloniaFact]
  public void Convert_NotBytes_GivesNull()
  {
    object? result = PngBytesToBitmapConverter.Instance.Convert("not bytes", typeof(IImage), null, CultureInfo.InvariantCulture);

    Assert.Null(result);
  }

  [AvaloniaFact]
  public void ConvertBack_Always_ThrowsNotSupportedException()
  {
    Assert.Throws<NotSupportedException>(
      () => PngBytesToBitmapConverter.Instance.ConvertBack(null, typeof(byte[]), null, CultureInfo.InvariantCulture));
  }
}