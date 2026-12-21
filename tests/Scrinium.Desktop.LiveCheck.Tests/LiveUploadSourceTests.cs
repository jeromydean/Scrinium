namespace Scrinium.Desktop.LiveCheck.Tests;

public sealed class LiveUploadSourceTests
{
  [Fact]
  public async Task OpenReadAsync_Content_ReturnsTheBytesWithNameAndLength()
  {
    LiveUploadSource source = new("a.pdf", [1, 2, 3]);

    using (Stream stream = await source.OpenReadAsync(TestContext.Current.CancellationToken))
    using (MemoryStream copy = new())
    {
      await stream.CopyToAsync(copy, TestContext.Current.CancellationToken);

      Assert.Equal([1, 2, 3], copy.ToArray());
    }

    Assert.Equal(("a.pdf", 3L), (source.Name, source.Length));
  }

  [Fact]
  public void Constructor_BadArguments_Throw()
  {
    Assert.Throws<ArgumentException>(() => new LiveUploadSource(" ", []));
    Assert.Throws<ArgumentNullException>(() => new LiveUploadSource("a.pdf", null!)); // null! tests the guard.
  }
}