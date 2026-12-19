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
    SourceFile file = SourceFile.CreateOriginal(Identity.New(), "blob", "a.pdf", ContentTypes.Pdf, 10, HashA, 2);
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
    Assert.Null(await _repository.GetByIdAsync(Identity.New(), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task FindOriginalByContentHashAsync_MatchingOriginal_ReturnsIt()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.New(), "blob", "a.pdf", ContentTypes.Pdf, 10, HashA, 2);
    await _repository.AddAsync(file, TestContext.Current.CancellationToken);

    SourceFile? found = await _repository.FindOriginalByContentHashAsync(HashA, TestContext.Current.CancellationToken);

    Assert.Equal(file.Id, found?.Id);
  }

  [Fact]
  public async Task FindOriginalByContentHashAsync_OnlyAConversionMatches_ReturnsNull()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.New(), "blob-1", "a.docx", "application/octet-stream", 10, HashA, null);
    await _repository.AddAsync(original, TestContext.Current.CancellationToken);
    await _repository.AddAsync(SourceFile.CreateConversion(Identity.New(), original, "blob-2", 20, HashB, 3), TestContext.Current.CancellationToken);

    Assert.Null(await _repository.FindOriginalByContentHashAsync(HashB, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task AddAsync_Conversion_PersistsLinkToOriginal()
  {
    SourceFile original = SourceFile.CreateOriginal(Identity.New(), "blob-1", "a.docx", "application/octet-stream", 10, HashA, null);
    SourceFile conversion = SourceFile.CreateConversion(Identity.New(), original, "blob-2", 20, HashB, 3);
    await _repository.AddAsync(original, TestContext.Current.CancellationToken);
    await _repository.AddAsync(conversion, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    SourceFile? loaded = await _repository.GetByIdAsync(conversion.Id, TestContext.Current.CancellationToken);

    Assert.Equal(original.Id, loaded?.ConvertedFromId);
  }

  [Fact]
  public async Task GetMetadataAsync_AddedPairs_ReturnsThemOrderedByOrdinal()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.New(), "blob", "a.pdf", ContentTypes.Pdf, 10, HashA, 2);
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
    SourceFile original = SourceFile.CreateOriginal(Identity.New(), "blob-1", "a.docx", "application/octet-stream", 10, HashA, null);
    SourceFile conversion = SourceFile.CreateConversion(Identity.New(), original, "blob-2", 20, HashB, 3);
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
    SourceFile file = SourceFile.CreateOriginal(Identity.New(), "blob", "a.pdf", ContentTypes.Pdf, 10, HashA, 2);
    await _repository.AddAsync(file, TestContext.Current.CancellationToken);

    Assert.Empty(await _repository.GetMetadataAsync(file.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetMetadataAsync_UnknownFile_ReturnsEmpty()
  {
    Assert.Empty(await _repository.GetMetadataAsync(Identity.New(), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task DeleteSourceFile_WithMetadata_DeletesItsPairs()
  {
    SourceFile file = SourceFile.CreateOriginal(Identity.New(), "blob", "a.pdf", ContentTypes.Pdf, 10, HashA, 2);
    await _repository.AddAsync(file, TestContext.Current.CancellationToken);
    await _repository.AddMetadataAsync([SourceFileMetadata.Create(file.Id, 0, "title", "a")], TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    _database.Context.SourceFiles.Remove(await _database.Context.SourceFiles.SingleAsync(TestContext.Current.CancellationToken));
    await _database.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

    Assert.Equal(0, await _database.Context.SourceFileMetadata.CountAsync(TestContext.Current.CancellationToken));
  }

  public void Dispose() => _database.Dispose();
}