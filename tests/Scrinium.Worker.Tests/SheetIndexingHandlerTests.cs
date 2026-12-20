using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Scrinium.Core.Constants;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Outbox;
using Scrinium.Core.ValueObjects;
using Scrinium.Worker.Handlers;

namespace Scrinium.Worker.Tests;

public class SheetIndexingHandlerTests
{
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
  private static readonly string Hash = new('a', 64);

  private readonly Mock<ISheetRepository> _sheets = new();
  private readonly Mock<ISourceFileRepository> _files = new();
  private readonly Mock<ISearchService> _search = new();
  private readonly SheetIndexingHandler _handler;
  private SheetIndexEntry? _indexed;

  public SheetIndexingHandlerTests()
  {
    _handler = new SheetIndexingHandler(_sheets.Object, _files.Object, _search.Object, NullLogger<SheetIndexingHandler>.Instance);
    _files.Setup(r => r.GetMetadataAsync(It.IsAny<Identity>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
    _search.Setup(s => s.IndexSheetAsync(It.IsAny<SheetIndexEntry>(), It.IsAny<CancellationToken>()))
      .Callback<SheetIndexEntry, CancellationToken>((entry, _) => _indexed = entry)
      .Returns(Task.CompletedTask);
  }

  [Fact]
  public void MessageType_Always_MatchesProducerConstant()
  {
    Assert.Equal(OutboxMessageTypes.SheetIndexed, _handler.MessageType);
  }

  [Fact]
  public async Task HandleAsync_Root_IndexesItWithItsOwnNumberFileAndMetadata()
  {
    SourceFile file = AddOriginal("Invoice.pdf");
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.New(), 10423, file.Id, 0, UploadedAt, "alice"));
    _files.Setup(r => r.GetMetadataAsync(file.Id, It.IsAny<CancellationToken>()))
      .ReturnsAsync([SourceFileMetadata.Create(file.Id, 0, "author", "Doe"), SourceFileMetadata.Create(file.Id, 1, "keyword", "tax")]);

    await _handler.HandleAsync(OutboxPayload.ForEntity(root.Id), CancellationToken.None);

    Assert.NotNull(_indexed);
    Assert.Same(root, _indexed.Sheet);
    Assert.Equal(10423, _indexed.DocumentNumber);
    Assert.Same(file, _indexed.OriginalFile);
    Assert.Equal([new MetadataEntry("author", "Doe"), new MetadataEntry("keyword", "tax")], _indexed.Metadata);
  }

  [Fact]
  public async Task HandleAsync_Child_LoadsItsRootForTheDocumentNumber()
  {
    SourceFile file = AddOriginal("a.pdf");
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.New(), 77, file.Id, 0, UploadedAt, "alice"));
    Sheet child = AddSheet(Sheet.CreateChild(Identity.New(), root, 1, file.Id, 1, UploadedAt, "alice"));

    await _handler.HandleAsync(OutboxPayload.ForEntity(child.Id), CancellationToken.None);

    Assert.NotNull(_indexed);
    Assert.Same(child, _indexed.Sheet);
    Assert.Equal(77, _indexed.DocumentNumber);
    _sheets.Verify(r => r.GetByIdAsync(root.Id, It.IsAny<CancellationToken>()), Times.Once);
  }

  [Fact]
  public async Task HandleAsync_ChildWhoseRootIsGone_IndexesWithoutANumber()
  {
    SourceFile file = AddOriginal("a.pdf");
    Sheet root = Sheet.CreateRoot(Identity.New(), 77, file.Id, 0, UploadedAt, "alice");
    Sheet child = AddSheet(Sheet.CreateChild(Identity.New(), root, 1, file.Id, 1, UploadedAt, "alice"));

    await _handler.HandleAsync(OutboxPayload.ForEntity(child.Id), CancellationToken.None);

    Assert.NotNull(_indexed);
    Assert.Null(_indexed.DocumentNumber);
  }

  [Fact]
  public async Task HandleAsync_SheetOnAConversion_FollowsConvertedFromIdToTheOriginalAndItsMetadata()
  {
    SourceFile original = AddOriginal("Report.docx");
    SourceFile conversion = SourceFile.CreateConversion(Identity.New(), original, "blob2", 900, new string('b', 64), 2);
    _files.Setup(r => r.GetByIdAsync(conversion.Id, It.IsAny<CancellationToken>())).ReturnsAsync(conversion);
    _files.Setup(r => r.GetMetadataAsync(original.Id, It.IsAny<CancellationToken>()))
      .ReturnsAsync([SourceFileMetadata.Create(original.Id, 0, "title", "Q1")]);
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.New(), 1, conversion.Id, 0, UploadedAt, "alice"));

    await _handler.HandleAsync(OutboxPayload.ForEntity(root.Id), CancellationToken.None);

    Assert.NotNull(_indexed);
    Assert.Same(original, _indexed.OriginalFile);
    Assert.Equal([new MetadataEntry("title", "Q1")], _indexed.Metadata);
  }

  [Fact]
  public async Task HandleAsync_MissingSourceFile_ThrowsAndDoesNotIndex()
  {
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.New(), 1, Identity.New(), 0, UploadedAt, "alice"));

    await Assert.ThrowsAsync<InvalidOperationException>(() => _handler.HandleAsync(OutboxPayload.ForEntity(root.Id), CancellationToken.None));

    _search.Verify(s => s.IndexSheetAsync(It.IsAny<SheetIndexEntry>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task HandleAsync_MissingOriginalOfAConversion_ThrowsAndDoesNotIndex()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.New(), "blob", "Report.docx", "application/msword", 10, Hash, null);
    SourceFile conversion = SourceFile.CreateConversion(Identity.New(), original, "blob2", 900, new string('b', 64), 2);
    _files.Setup(r => r.GetByIdAsync(conversion.Id, It.IsAny<CancellationToken>())).ReturnsAsync(conversion);
    Sheet root = AddSheet(Sheet.CreateRoot(Identity.New(), 1, conversion.Id, 0, UploadedAt, "alice"));

    await Assert.ThrowsAsync<InvalidOperationException>(() => _handler.HandleAsync(OutboxPayload.ForEntity(root.Id), CancellationToken.None));

    _search.Verify(s => s.IndexSheetAsync(It.IsAny<SheetIndexEntry>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Fact]
  public async Task HandleAsync_MissingSheet_DoesNotIndex()
  {
    await _handler.HandleAsync(OutboxPayload.ForEntity(Identity.New()), CancellationToken.None);

    _search.Verify(s => s.IndexSheetAsync(It.IsAny<SheetIndexEntry>(), It.IsAny<CancellationToken>()), Times.Never);
  }

  [Theory]
  [InlineData("")]
  [InlineData("{}")]
  [InlineData("not json")]
  public async Task HandleAsync_InvalidPayload_ThrowsFormatException(string payload)
  {
    await Assert.ThrowsAsync<FormatException>(() => _handler.HandleAsync(payload, CancellationToken.None));
  }

  private Sheet AddSheet(Sheet sheet)
  {
    _sheets.Setup(r => r.GetByIdAsync(sheet.Id, It.IsAny<CancellationToken>())).ReturnsAsync(sheet);
    return sheet;
  }

  private SourceFile AddOriginal(string fileName)
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.New(), "blob", fileName, "application/pdf", 1234, Hash, 2);
    _files.Setup(r => r.GetByIdAsync(file.Id, It.IsAny<CancellationToken>())).ReturnsAsync(file);
    return file;
  }
}