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

  public void Dispose() => _database.Dispose();
}