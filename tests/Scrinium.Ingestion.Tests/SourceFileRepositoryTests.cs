using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// Lives here because this project already has the SQLite provider (see PLAN.md).
public sealed class SourceFileRepositoryTests : IDisposable
{
  private static readonly string HashA = new('a', SourceFile.ContentHashLength);
  private static readonly string HashB = new('b', SourceFile.ContentHashLength);

  private readonly SqliteTestDatabase _database = new();
  private readonly SourceFileRepository _repository;

  public SourceFileRepositoryTests()
  {
    _repository = new SourceFileRepository(_database.Context);
  }

  [Fact]
  public async Task GetByIdAsync_AddedFile_ReturnsIt()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, HashA, 2);
    await _repository.AddAsync(file, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    SourceFile? loaded = await _repository.GetByIdAsync(file.Id, TestContext.Current.CancellationToken);

    Assert.NotNull(loaded);
    Assert.Equal("blob", loaded.BlobKey);
    Assert.Equal(2, loaded.PageCount);
    Assert.Null(loaded.ConvertedFromId);
  }

  [Fact]
  public async Task GetByIdAsync_Unknown_ReturnsNull()
  {
    Assert.Null(await _repository.GetByIdAsync(Identity.FromGuid(Guid.NewGuid()), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task FindOriginalByContentHashAsync_MatchingOriginal_ReturnsIt()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, HashA, 2);
    await _repository.AddAsync(file, TestContext.Current.CancellationToken);

    SourceFile? found = await _repository.FindOriginalByContentHashAsync(HashA, TestContext.Current.CancellationToken);

    Assert.Equal(file.Id, found?.Id);
  }

  [Fact]
  public async Task FindOriginalByContentHashAsync_OnlyAConversionMatches_ReturnsNull()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "a.docx", ContentTypes.Docx, 10, HashA, null);
    await _repository.AddAsync(original, TestContext.Current.CancellationToken);
    await _repository.AddAsync(SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, HashB, 3), TestContext.Current.CancellationToken);

    Assert.Null(await _repository.FindOriginalByContentHashAsync(HashB, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task FindConversionAsync_OriginalWithAConversion_ReturnsTheConversion()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "a.docx", ContentTypes.Docx, 10, HashA);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, HashB);
    await _repository.AddAsync(original, TestContext.Current.CancellationToken);
    await _repository.AddAsync(conversion, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    SourceFile? found = await _repository.FindConversionAsync(original.Id, TestContext.Current.CancellationToken);

    Assert.NotNull(found);
    Assert.Equal((conversion.Id, SourceFileStatus.Pending), (found.Id, found.Status));
  }

  [Fact]
  public async Task FindConversionAsync_OriginalWithoutAConversion_ReturnsNull()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "a.docx", ContentTypes.Docx, 10, HashA);
    await _repository.AddAsync(original, TestContext.Current.CancellationToken);

    Assert.Null(await _repository.FindConversionAsync(original.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task FindConversionAsync_AConversionsId_ReturnsNull()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "a.docx", ContentTypes.Docx, 10, HashA);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, HashB);
    await _repository.AddAsync(original, TestContext.Current.CancellationToken);
    await _repository.AddAsync(conversion, TestContext.Current.CancellationToken);

    Assert.Null(await _repository.FindConversionAsync(conversion.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task AddAsync_SecondConversionOfTheSameOriginal_IsRefused()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "a.docx", ContentTypes.Docx, 10, HashA);
    await _repository.AddAsync(original, TestContext.Current.CancellationToken);
    await _repository.AddAsync(SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, HashB), TestContext.Current.CancellationToken);

    await Assert.ThrowsAsync<DbUpdateException>(() => _repository.AddAsync(SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-3", 20, HashB), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task AddAsync_Conversion_PersistsLinkToOriginal()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "a.docx", ContentTypes.Docx, 10, HashA, null);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, HashB, 3);
    await _repository.AddAsync(original, TestContext.Current.CancellationToken);
    await _repository.AddAsync(conversion, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    SourceFile? loaded = await _repository.GetByIdAsync(conversion.Id, TestContext.Current.CancellationToken);

    Assert.Equal(original.Id, loaded?.ConvertedFromId);
  }

  [Fact]
  public async Task GetMetadataAsync_AddedPairs_ReturnsThemOrderedByOrdinal()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, HashA, 2);
    await _repository.AddAsync(file, TestContext.Current.CancellationToken);
    await _repository.AddMetadataAsync(
      [
        SourceFileMetadata.Create(file.Id, 2, "keyword", "scrinium"),
        SourceFileMetadata.Create(file.Id, 0, "title", "a"),
        SourceFileMetadata.Create(file.Id, 1, "keyword", "synthetic"),
      ],
      TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    IReadOnlyList<SourceFileMetadata> metadata = await _repository.GetMetadataAsync(file.Id, TestContext.Current.CancellationToken);

    Assert.Equal([0, 1, 2], metadata.Select(m => m.Ordinal));
    Assert.Equal(["title", "keyword", "keyword"], metadata.Select(m => m.Key));
    Assert.Equal(["a", "synthetic", "scrinium"], metadata.Select(m => m.Value));
    Assert.All(metadata, m => Assert.Equal(file.Id, m.SourceFileId));
  }

  [Fact]
  public async Task GetMetadataAsync_Conversion_ReturnsTheOriginalsPairs()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "a.docx", ContentTypes.Docx, 10, HashA, null);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, HashB, 3);
    await _repository.AddAsync(original, TestContext.Current.CancellationToken);
    await _repository.AddAsync(conversion, TestContext.Current.CancellationToken);
    await _repository.AddMetadataAsync([SourceFileMetadata.Create(original.Id, 0, "author", "Synthetic Author")], TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    IReadOnlyList<SourceFileMetadata> metadata = await _repository.GetMetadataAsync(conversion.Id, TestContext.Current.CancellationToken);

    SourceFileMetadata pair = Assert.Single(metadata);
    Assert.Equal(original.Id, pair.SourceFileId);
    Assert.Equal(("author", "Synthetic Author"), (pair.Key, pair.Value));
  }

  [Fact]
  public async Task GetMetadataAsync_FileWithoutMetadata_ReturnsEmpty()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, HashA, 2);
    await _repository.AddAsync(file, TestContext.Current.CancellationToken);

    Assert.Empty(await _repository.GetMetadataAsync(file.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetMetadataAsync_UnknownFile_ReturnsEmpty()
  {
    Assert.Empty(await _repository.GetMetadataAsync(Identity.FromGuid(Guid.NewGuid()), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task DeleteSourceFile_WithMetadata_DeletesItsPairs()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, HashA, 2);
    await _repository.AddAsync(file, TestContext.Current.CancellationToken);
    await _repository.AddMetadataAsync([SourceFileMetadata.Create(file.Id, 0, "title", "a")], TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    _database.Context.SourceFiles.Remove(await _database.Context.SourceFiles.SingleAsync(TestContext.Current.CancellationToken));
    await _database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

    Assert.Equal(0, await _database.Context.SourceFileMetadata.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetByIdsAsync_KnownUnknownAndRepeatedIds_ReturnsEachKnownFileOnce()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "a.docx", ContentTypes.Docx, 10, HashA, null);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, HashB, 3);
    await _repository.AddAsync(original, TestContext.Current.CancellationToken);
    await _repository.AddAsync(conversion, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    IReadOnlyList<SourceFile> loaded = await _repository.GetByIdsAsync([conversion.Id, Identity.FromGuid(Guid.NewGuid()), original.Id, conversion.Id], TestContext.Current.CancellationToken);

    Assert.Equal([original.Id, conversion.Id], loaded.Select(f => f.Id).OrderBy(id => id == original.Id ? 0 : 1));
    Assert.Equal(original.Id, loaded.Single(f => f.Id == conversion.Id).ConvertedFromId);
  }

  [Fact]
  public async Task GetByIdsAsync_NoIds_ReturnsEmpty()
  {
    await _repository.AddAsync(SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, HashA, 2), TestContext.Current.CancellationToken);

    Assert.Empty(await _repository.GetByIdsAsync([], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetByIdsAsync_OnlyUnknownIds_ReturnsEmpty()
  {
    Assert.Empty(await _repository.GetByIdsAsync([Identity.FromGuid(Guid.NewGuid())], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetMetadataForFilesAsync_SeveralFiles_GroupsThePairsByFileInOrdinalOrder()
  {
    SourceFile first = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "a.pdf", ContentTypes.Pdf, 10, HashA, 2);
    SourceFile second = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-2", "b.pdf", ContentTypes.Pdf, 10, HashB, 2);
    SourceFile bare = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-3", "c.pdf", ContentTypes.Pdf, 10, new string('c', SourceFile.ContentHashLength), 2);
    await _repository.AddAsync(first, TestContext.Current.CancellationToken);
    await _repository.AddAsync(second, TestContext.Current.CancellationToken);
    await _repository.AddAsync(bare, TestContext.Current.CancellationToken);
    await _repository.AddMetadataAsync(
      [
        SourceFileMetadata.Create(first.Id, 1, "keyword", "synthetic"),
        SourceFileMetadata.Create(second.Id, 0, "author", "Synthetic Author"),
        SourceFileMetadata.Create(first.Id, 0, "title", "a"),
      ],
      TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    IReadOnlyDictionary<Identity, IReadOnlyList<SourceFileMetadata>> metadata =
      await _repository.GetMetadataForFilesAsync([first.Id, second.Id, bare.Id], TestContext.Current.CancellationToken);

    Assert.Equal(2, metadata.Count);
    Assert.Equal(["title", "keyword"], metadata[first.Id].Select(m => m.Key));
    Assert.Equal([0, 1], metadata[first.Id].Select(m => m.Ordinal));
    Assert.Equal(("author", "Synthetic Author"), (Assert.Single(metadata[second.Id]).Key, metadata[second.Id][0].Value));
    Assert.False(metadata.ContainsKey(bare.Id));
  }

  [Fact]
  public async Task GetMetadataForFilesAsync_Conversion_DoesNotFollowItToTheOriginal()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-1", "a.docx", ContentTypes.Docx, 10, HashA, null);
    SourceFile conversion = SourceFile.CreateConversion(Identity.FromGuid(Guid.NewGuid()), original, "blob-2", 20, HashB, 3);
    await _repository.AddAsync(original, TestContext.Current.CancellationToken);
    await _repository.AddAsync(conversion, TestContext.Current.CancellationToken);
    await _repository.AddMetadataAsync([SourceFileMetadata.Create(original.Id, 0, "author", "Synthetic Author")], TestContext.Current.CancellationToken);

    Assert.Empty(await _repository.GetMetadataForFilesAsync([conversion.Id], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetMetadataForFilesAsync_NoIds_ReturnsEmpty()
  {
    Assert.Empty(await _repository.GetMetadataForFilesAsync([], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetMetadataForFilesAsync_UnknownIds_ReturnsEmpty()
  {
    Assert.Empty(await _repository.GetMetadataForFilesAsync([Identity.FromGuid(Guid.NewGuid())], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetPageTextsAsync_StoredTexts_ReturnsTheFilesTextsByPageWithTheirSources()
  {
    SourceFile file = await AddPdfAsync(HashA);
    SourceFile other = await AddPdfAsync(HashB);
    await _repository.AddPageTextsAsync(
      [
        PageText.Create(file.Id, 1, "Scanned", PageTextSource.Ocr),
        PageText.Create(file.Id, 0, "Text layer", PageTextSource.TextLayer),
        PageText.Create(other.Id, 0, "Other file", PageTextSource.TextLayer),
      ],
      TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    IReadOnlyList<PageText> texts = await _repository.GetPageTextsAsync(file.Id, TestContext.Current.CancellationToken);

    Assert.Equal([(0, "Text layer", PageTextSource.TextLayer), (1, "Scanned", PageTextSource.Ocr)], texts.Select(t => (t.SourceIndex, t.Text, t.Source)));
    Assert.Empty(_database.Context.ChangeTracker.Entries<PageText>());
  }

  [Fact]
  public async Task GetPageTextsAsync_NoTexts_ReturnsEmpty()
  {
    SourceFile file = await AddPdfAsync(HashA);

    Assert.Empty(await _repository.GetPageTextsAsync(file.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task UpsertPageTextsAsync_SomePages_ReplacesThoseAndKeepsTheOthers()
  {
    SourceFile file = await AddPdfAsync(HashA);
    await _repository.AddPageTextsAsync(
      [
        PageText.Create(file.Id, 0, "Keep me", PageTextSource.TextLayer),
        PageText.Create(file.Id, 1, "Page 2", PageTextSource.TextLayer),
      ],
      TestContext.Current.CancellationToken);
    IReadOnlyList<PageText> loaded = await _repository.GetPageTextsAsync(file.Id, TestContext.Current.CancellationToken);

    await _repository.UpsertPageTextsAsync(
      file.Id,
      [PageText.Create(file.Id, 1, "Page 2 read by OCR", PageTextSource.Ocr), PageText.Create(file.Id, 2, "New page", PageTextSource.Ocr)],
      TestContext.Current.CancellationToken);

    _database.Context.ChangeTracker.Clear();
    List<PageText> texts = await _database.Context.PageTexts.OrderBy(t => t.SourceIndex).ToListAsync(TestContext.Current.CancellationToken);
    Assert.Equal(
      [(0, "Keep me", PageTextSource.TextLayer), (1, "Page 2 read by OCR", PageTextSource.Ocr), (2, "New page", PageTextSource.Ocr)],
      texts.Select(t => (t.SourceIndex, t.Text, t.Source)));
    Assert.Equal(2, loaded.Count);
  }

  [Fact]
  public async Task UpsertPageTextsAsync_SamePageTwiceInOneContext_KeepsTheLastText()
  {
    SourceFile file = await AddPdfAsync(HashA);
    await _repository.UpsertPageTextsAsync(file.Id, [PageText.Create(file.Id, 0, "first", PageTextSource.Ocr)], TestContext.Current.CancellationToken);

    await _repository.UpsertPageTextsAsync(file.Id, [PageText.Create(file.Id, 0, "second", PageTextSource.Ocr)], TestContext.Current.CancellationToken);

    _database.Context.ChangeTracker.Clear();
    PageText text = await _database.Context.PageTexts.SingleAsync(TestContext.Current.CancellationToken);
    Assert.Equal("second", text.Text);
  }

  [Fact]
  public async Task UpsertPageTextsAsync_Empty_ChangesNothing()
  {
    SourceFile file = await AddPdfAsync(HashA);
    await _repository.AddPageTextsAsync([PageText.Create(file.Id, 0, "stays", PageTextSource.TextLayer)], TestContext.Current.CancellationToken);

    await _repository.UpsertPageTextsAsync(file.Id, [], TestContext.Current.CancellationToken);

    Assert.Equal(1, await _database.Context.PageTexts.CountAsync(TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task UpsertPageTextsAsync_TextOfAnotherFile_ThrowsArgumentException()
  {
    SourceFile file = await AddPdfAsync(HashA);
    SourceFile other = await AddPdfAsync(HashB);

    await Assert.ThrowsAsync<ArgumentException>(() => _repository.UpsertPageTextsAsync(
      file.Id, [PageText.Create(other.Id, 0, "x", PageTextSource.Ocr)], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task UpsertPageTextsAsync_PageGivenTwice_ThrowsArgumentException()
  {
    SourceFile file = await AddPdfAsync(HashA);

    await Assert.ThrowsAsync<ArgumentException>(() => _repository.UpsertPageTextsAsync(
      file.Id, [PageText.Create(file.Id, 0, "a", PageTextSource.Ocr), PageText.Create(file.Id, 0, "b", PageTextSource.Ocr)], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task ReopenIfFailedAsync_FailedFile_SetsItPending()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, HashA);
    file.MarkFailed();
    await _repository.AddAsync(file, TestContext.Current.CancellationToken);

    Assert.True(await _repository.ReopenIfFailedAsync(file.Id, TestContext.Current.CancellationToken));

    _database.Context.ChangeTracker.Clear();
    Assert.Equal(SourceFileStatus.Pending, (await _repository.GetByIdAsync(file.Id, TestContext.Current.CancellationToken))?.Status);
  }

  [Fact]
  public async Task ReopenIfFailedAsync_FileNotFailed_ReturnsFalseAndKeepsIt()
  {
    SourceFile file = await AddPdfAsync(HashA);

    Assert.False(await _repository.ReopenIfFailedAsync(file.Id, TestContext.Current.CancellationToken));

    _database.Context.ChangeTracker.Clear();
    Assert.Equal(SourceFileStatus.Ready, (await _repository.GetByIdAsync(file.Id, TestContext.Current.CancellationToken))?.Status);
  }

  private async Task<SourceFile> AddPdfAsync(string hash)
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob-" + hash[0], "a.pdf", ContentTypes.Pdf, 10, hash, 3);
    await _repository.AddAsync(file, TestContext.Current.CancellationToken);
    return file;
  }

  public void Dispose() => _database.Dispose();

  [Fact]
  public async Task ReplacePageBarcodesAsync_ReadAgain_ReplacesThatFilesBarcodesOnly()
  {
    CancellationToken ct = TestContext.Current.CancellationToken;
    SourceFile file = await AddPdfAsync(HashA);
    SourceFile other = await AddPdfAsync(HashB);
    await _repository.ReplacePageBarcodesAsync(other.Id, [Barcode(other, "other")], ct);
    await _repository.ReplacePageBarcodesAsync(file.Id, [Barcode(file, "old"), Barcode(file, "older", ordinal: 1)], ct);
    _database.Context.ChangeTracker.Clear();

    await _repository.ReplacePageBarcodesAsync(file.Id, [Barcode(file, "new")], ct);

    _database.Context.ChangeTracker.Clear();
    Assert.Equal(["new", "other"], (await _database.Context.PageBarcodes.ToListAsync(ct)).Select(b => b.Value).Order(StringComparer.Ordinal));

    await _repository.ReplacePageBarcodesAsync(file.Id, [], ct);

    Assert.Equal("other", (await _database.Context.PageBarcodes.AsNoTracking().SingleAsync(ct)).Value);
  }

  [Fact]
  public async Task ReplacePageBarcodesAsync_BarcodeOfAnotherFile_ThrowsArgumentException()
  {
    SourceFile file = await AddPdfAsync(HashA);
    SourceFile other = await AddPdfAsync(HashB);

    await Assert.ThrowsAsync<ArgumentException>(() => _repository.ReplacePageBarcodesAsync(file.Id, [Barcode(other, "x")], TestContext.Current.CancellationToken));
  }

  private static PageBarcode Barcode(SourceFile file, string value, int ordinal = 0) =>
    PageBarcode.Create(file.Id, 0, ordinal, BarcodeType.Code128, value, new BarcodeCorners(new(0.1, 0.1), new(0.3, 0.1), new(0.3, 0.2), new(0.1, 0.2)));
}