using Avalonia.Platform.Storage;
using Moq;
using Scrinium.Client.Uploads;
using Scrinium.Desktop.Storage;

namespace Scrinium.Desktop.Tests.Storage;

public sealed class StorageFileUploadSourceTests
{
  [Fact]
  public async Task CreateAsync_SizeKnown_UsesItWithoutOpeningTheFile()
  {
    Mock<IStorageFile> file = File("Invoice.pdf", size: 1234, content: [1]);

    StorageFileUploadSource source = await StorageFileUploadSource.CreateAsync(file.Object, TestContext.Current.CancellationToken);

    Assert.Equal("Invoice.pdf", source.Name);
    Assert.Equal(1234, source.Length);
    file.Verify(f => f.OpenReadAsync(), Times.Never);
  }

  [Theory]
  [InlineData(null)]
  [InlineData(0UL)]
  public async Task CreateAsync_SizeUnknownOrZero_ReadsTheLengthFromTheStream(ulong? size)
  {
    Mock<IStorageFile> file = File("scan.png", size, content: new byte[42]);

    StorageFileUploadSource source = await StorageFileUploadSource.CreateAsync(file.Object, TestContext.Current.CancellationToken);

    Assert.Equal(42, source.Length);
  }

  [Fact]
  public async Task CreateAsync_PropertiesAndStreamFail_LengthIsZero()
  {
    Mock<IStorageFile> file = new();
    file.Setup(f => f.Name).Returns("locked.pdf");
    file.Setup(f => f.GetBasicPropertiesAsync()).ThrowsAsync(new IOException("in use"));
    file.Setup(f => f.OpenReadAsync()).ThrowsAsync(new IOException("in use"));

    StorageFileUploadSource source = await StorageFileUploadSource.CreateAsync(file.Object, TestContext.Current.CancellationToken);

    Assert.Equal(0, source.Length);
  }

  [Fact]
  public async Task OpenReadAsync_Always_ReturnsTheFilesStream()
  {
    Mock<IStorageFile> file = File("a.pdf", size: 3, content: [7, 8, 9]);
    StorageFileUploadSource source = await StorageFileUploadSource.CreateAsync(file.Object, TestContext.Current.CancellationToken);

    using (Stream stream = await source.OpenReadAsync(TestContext.Current.CancellationToken))
    using (MemoryStream copy = new())
    {
      await stream.CopyToAsync(copy, TestContext.Current.CancellationToken);
      Assert.Equal([7, 8, 9], copy.ToArray());
    }
  }

  [Fact]
  public async Task FromItemsAsync_FilesAndFolders_KeepsTheFilesInOrder()
  {
    Mock<IStorageFolder> folder = new();
    folder.Setup(f => f.Name).Returns("Scans");

    IReadOnlyList<IUploadSource> sources = await StorageFileUploadSource.FromItemsAsync(
      [File("b.pdf", 1, [1]).Object, folder.Object, File("a.png", 2, [1, 2]).Object],
      TestContext.Current.CancellationToken);

    Assert.Equal(["b.pdf", "a.png"], sources.Select(s => s.Name));
  }

  [Fact]
  public async Task FromItemsAsync_Null_ReturnsEmpty()
  {
    Assert.Empty(await StorageFileUploadSource.FromItemsAsync(null, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task PickFilesAsync_NoWindow_ReturnsEmpty()
  {
    AvaloniaFilePicker picker = new(() => null);

    Assert.Empty(await picker.PickFilesAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public void AvaloniaFilePicker_FileTypes_MatchTheUploadRules()
  {
    IReadOnlyList<string> patterns = AvaloniaFilePicker.DocumentFiles.Patterns ?? [];

    Assert.NotEmpty(patterns);
    Assert.All(patterns, p => Assert.True(UploadFileRules.Check("file" + p.TrimStart('*'), 1).IsAllowed, p));
  }

  private static Mock<IStorageFile> File(string name, ulong? size, byte[] content)
  {
    Mock<IStorageFile> file = new();
    file.Setup(f => f.Name).Returns(name);
    file.Setup(f => f.GetBasicPropertiesAsync()).ReturnsAsync(new StorageItemProperties(size, null, null));
    file.Setup(f => f.OpenReadAsync()).ReturnsAsync(() => new MemoryStream(content));
    return file;
  }
}