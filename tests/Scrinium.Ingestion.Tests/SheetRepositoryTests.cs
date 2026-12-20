using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.Ingestion.Tests;

// Lives here because this project already has the SQLite provider (see PLAN.md).
public sealed class SheetRepositoryTests : IDisposable
{
  private readonly SqliteTestDatabase _database = new();
  private readonly AclRepository _aclRepository;
  private readonly SheetRepository _repository;
  private readonly SourceFile _sourceFile;
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 10, 15, 30, TimeSpan.Zero);
  private const string Uploader = "alice";
  private long _lastNumber;

  public SheetRepositoryTests()
  {
    _aclRepository = new AclRepository(_database.Context, new SequentialIdGenerator());
    _repository = new SheetRepository(_database.Context, _aclRepository);
    _sourceFile = SourceFile.CreateOriginal(Identity.FromGuid(Guid.NewGuid()), "blob", "a.pdf", ContentTypes.Pdf, 10, new string('a', SourceFile.ContentHashLength), 5);
    _database.Context.SourceFiles.Add(_sourceFile);
    _database.Context.SaveChanges();
  }

  [Fact]
  public async Task GetByIdAsync_Root_ReturnsSheetWithItsAclTokens()
  {
    Sheet root = await AddRootAsync();
    await _aclRepository.AddAsync(root.Id, ["user_alice", "role_admin"], TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    Sheet? loaded = await _repository.GetByIdAsync(root.Id, TestContext.Current.CancellationToken);

    Assert.NotNull(loaded);
    Assert.True(loaded.IsRoot);
    Assert.Equal(root.DocumentNumber, loaded.DocumentNumber);
    Assert.Equal(_sourceFile.Id, loaded.SourceFileId);
    Assert.Equal(["role_admin", "user_alice"], loaded.AllowedAccessTokens.Order());
  }

  [Fact]
  public async Task GetByIdAsync_Sheets_RoundTripDocumentNumberAndUploadFacts()
  {
    Sheet root = Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 10423, _sourceFile.Id, 0, UploadedAt, Uploader);
    await _repository.AddAsync(root, TestContext.Current.CancellationToken);
    Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), root, 1, _sourceFile.Id, 1, UploadedAt.AddMinutes(5), "bob");
    await _repository.AddAsync(child, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    Sheet? loadedRoot = await _repository.GetByIdAsync(root.Id, TestContext.Current.CancellationToken);
    Sheet? loadedChild = await _repository.GetByIdAsync(child.Id, TestContext.Current.CancellationToken);

    Assert.NotNull(loadedRoot);
    Assert.NotNull(loadedChild);
    Assert.Equal((10423L, UploadedAt, Uploader), (loadedRoot.DocumentNumber, loadedRoot.UploadedAt, loadedRoot.UploadedBy));
    Assert.Equal(((long?)null, UploadedAt.AddMinutes(5), "bob"), (loadedChild.DocumentNumber, loadedChild.UploadedAt, loadedChild.UploadedBy));
  }

  [Fact]
  public async Task AddAsync_DuplicateDocumentNumber_IsRejectedByUniqueIndex()
  {
    await _repository.AddAsync(Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 7, _sourceFile.Id, 0, UploadedAt, Uploader), TestContext.Current.CancellationToken);
    Sheet duplicate = Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 7, _sourceFile.Id, 1, UploadedAt, Uploader);

    await Assert.ThrowsAsync<DbUpdateException>(() => _repository.AddAsync(duplicate, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetByIdAsync_Child_ReturnsSheetWithoutTokens()
  {
    Sheet root = await AddRootAsync();
    await _aclRepository.AddAsync(root.Id, ["user_alice"], TestContext.Current.CancellationToken);
    Sheet child = await AddChildAsync(root, 1);
    _database.Context.ChangeTracker.Clear();

    Sheet? loaded = await _repository.GetByIdAsync(child.Id, TestContext.Current.CancellationToken);

    Assert.NotNull(loaded);
    Assert.Equal(root.Id, loaded.ParentSheetId);
    Assert.Empty(loaded.AllowedAccessTokens);
  }

  [Theory]
  [InlineData("Root page text")]
  [InlineData("")]
  public async Task GetByIdAsync_PageHasText_SetsPageText(string text)
  {
    Sheet root = await AddRootAsync();
    await AddPageTextAsync(0, text);
    await AddPageTextAsync(1, "Another page");
    _database.Context.ChangeTracker.Clear();

    Sheet? loaded = await _repository.GetByIdAsync(root.Id, TestContext.Current.CancellationToken);

    Assert.NotNull(loaded);
    Assert.Equal(text, loaded.PageText);
  }

  [Fact]
  public async Task GetByIdAsync_PageWithoutTextRow_LeavesPageTextNull()
  {
    Sheet root = await AddRootAsync();
    await AddPageTextAsync(1, "Another page");
    _database.Context.ChangeTracker.Clear();

    Sheet? loaded = await _repository.GetByIdAsync(root.Id, TestContext.Current.CancellationToken);

    Assert.NotNull(loaded);
    Assert.Null(loaded.PageText);
  }

  [Fact]
  public async Task GetChildrenAsync_SomePagesHaveText_SetsEachChildsPageText()
  {
    Sheet root = await AddRootAsync();
    Sheet first = await AddChildAsync(root, 1);
    Sheet second = await AddChildAsync(root, 2);
    await AddPageTextAsync(1, "Page one");
    _database.Context.ChangeTracker.Clear();

    IReadOnlyList<Sheet> children = await _repository.GetChildrenAsync(root.Id, TestContext.Current.CancellationToken);

    Assert.Equal([first.Id, second.Id], children.Select(c => c.Id));
    Assert.Equal(["Page one", null], children.Select(c => c.PageText));
  }

  [Fact]
  public async Task GetByIdAsync_Unknown_ReturnsNull()
  {
    Assert.Null(await _repository.GetByIdAsync(Identity.FromGuid(Guid.NewGuid()), TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetChildrenAsync_ChildrenAddedOutOfOrder_ReturnsThemBySequenceNumber()
  {
    Sheet root = await AddRootAsync();
    Sheet second = await AddChildAsync(root, 2);
    Sheet first = await AddChildAsync(root, 1);
    await AddChildAsync(await AddRootAsync(), 1);

    IReadOnlyList<Sheet> children = await _repository.GetChildrenAsync(root.Id, TestContext.Current.CancellationToken);

    Assert.Equal([first.Id, second.Id], children.Select(c => c.Id));
  }

  [Fact]
  public async Task GetChildrenAsync_RootWithoutChildren_ReturnsEmpty()
  {
    Sheet root = await AddRootAsync();

    Assert.Empty(await _repository.GetChildrenAsync(root.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task HasChildrenAsync_WithAndWithoutChildren_ReportsCorrectly()
  {
    Sheet parent = await AddRootAsync();
    Sheet lonely = await AddRootAsync();
    await AddChildAsync(parent, 1);

    Assert.True(await _repository.HasChildrenAsync(parent.Id, TestContext.Current.CancellationToken));
    Assert.False(await _repository.HasChildrenAsync(lonely.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetNextSequenceNumberAsync_NoChildren_ReturnsOne()
  {
    Sheet root = await AddRootAsync();

    Assert.Equal(1, await _repository.GetNextSequenceNumberAsync(root.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetNextSequenceNumberAsync_WithChildren_ReturnsOneAfterTheLast()
  {
    Sheet root = await AddRootAsync();
    await AddChildAsync(root, 1);
    await AddChildAsync(root, 4);

    Assert.Equal(5, await _repository.GetNextSequenceNumberAsync(root.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task UpdateAsync_PromotedChild_PersistsAsRoot()
  {
    Sheet root = await AddRootAsync();
    Sheet child = await AddChildAsync(root, 1);

    child.Promote(900);
    await _repository.UpdateAsync(child, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    Sheet stored = await _database.Context.Sheets.SingleAsync(s => s.Id == child.Id, TestContext.Current.CancellationToken);
    Assert.Null(stored.ParentSheetId);
    Assert.Equal(0, stored.SequenceNumber);
    Assert.Equal(900, stored.DocumentNumber);
  }

  [Fact]
  public async Task UpdateAsync_DemotedRoot_PersistsAsChild()
  {
    Sheet newRoot = await AddRootAsync();
    Sheet sheet = await AddRootAsync();

    sheet.Demote(newRoot, 3);
    await _repository.UpdateAsync(sheet, TestContext.Current.CancellationToken);
    _database.Context.ChangeTracker.Clear();

    Sheet stored = await _database.Context.Sheets.SingleAsync(s => s.Id == sheet.Id, TestContext.Current.CancellationToken);
    Assert.Equal(newRoot.Id, stored.ParentSheetId);
    Assert.Equal(3, stored.SequenceNumber);
    Assert.Null(stored.DocumentNumber);
  }

  [Fact]
  public async Task AddAsync_ChildOfUnknownRoot_IsRejectedByForeignKey()
  {
    Sheet unsavedRoot = Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 999, _sourceFile.Id, 0, UploadedAt, Uploader);
    Sheet orphan = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), unsavedRoot, 1, _sourceFile.Id, 1, UploadedAt, Uploader);

    await Assert.ThrowsAsync<DbUpdateException>(() => _repository.AddAsync(orphan, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task AddAsync_DuplicatePositionInBundle_IsRejectedByUniqueIndex()
  {
    Sheet root = await AddRootAsync();
    await AddChildAsync(root, 1);

    await Assert.ThrowsAsync<DbUpdateException>(() => AddChildAsync(root, 1));
  }

  [Fact]
  public async Task AddAsync_SamePositionInDifferentBundles_IsAllowed()
  {
    Sheet first = await AddRootAsync();
    Sheet second = await AddRootAsync();

    await AddChildAsync(first, 1);
    await AddChildAsync(second, 1);

    Assert.Single(await _repository.GetChildrenAsync(first.Id, TestContext.Current.CancellationToken));
    Assert.Single(await _repository.GetChildrenAsync(second.Id, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task RemoveAllAsync_Resource_RemovesOnlyItsAclRows()
  {
    Identity resource = Identity.FromGuid(Guid.NewGuid());
    Identity other = Identity.FromGuid(Guid.NewGuid());
    await _aclRepository.AddAsync(resource, ["user_alice", "role_admin"], TestContext.Current.CancellationToken);
    await _aclRepository.AddAsync(other, ["user_bob"], TestContext.Current.CancellationToken);

    await _aclRepository.RemoveAllAsync(resource, TestContext.Current.CancellationToken);

    Assert.Empty(await _aclRepository.GetTokensForResourceAsync(resource, TestContext.Current.CancellationToken));
    Assert.Equal(["user_bob"], await _aclRepository.GetTokensForResourceAsync(other, TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetByIdsAsync_RootsAndChildren_ReturnsEachWithItsTokensAndPageText()
  {
    Sheet root = await AddRootAsync();
    await _aclRepository.AddAsync(root.Id, ["user_alice", "role_admin"], TestContext.Current.CancellationToken);
    Sheet otherRoot = await AddRootAsync();
    await _aclRepository.AddAsync(otherRoot.Id, ["user_bob"], TestContext.Current.CancellationToken);
    Sheet child = await AddChildAsync(root, 1);
    await AddPageTextAsync(0, "Root text");
    await AddPageTextAsync(1, "Child text");
    _database.Context.ChangeTracker.Clear();

    IReadOnlyList<Sheet> loaded = await _repository.GetByIdsAsync([root.Id, child.Id, otherRoot.Id], TestContext.Current.CancellationToken);

    Dictionary<Identity, Sheet> byId = loaded.ToDictionary(s => s.Id);
    Assert.Equal(3, byId.Count);
    Assert.Equal(["role_admin", "user_alice"], byId[root.Id].AllowedAccessTokens.Order());
    Assert.Equal(["user_bob"], byId[otherRoot.Id].AllowedAccessTokens);
    Assert.Empty(byId[child.Id].AllowedAccessTokens);
    Assert.Equal(root.Id, byId[child.Id].ParentSheetId);
    Assert.Equal("Root text", byId[root.Id].PageText);
    Assert.Equal("Child text", byId[child.Id].PageText);
  }

  [Fact]
  public async Task GetByIdsAsync_UnknownAndRepeatedIds_ReturnsEachKnownSheetOnce()
  {
    Sheet root = await AddRootAsync();
    _database.Context.ChangeTracker.Clear();

    IReadOnlyList<Sheet> loaded = await _repository.GetByIdsAsync([root.Id, Identity.FromGuid(Guid.NewGuid()), root.Id], TestContext.Current.CancellationToken);

    Assert.Equal(root.Id, Assert.Single(loaded).Id);
  }

  [Fact]
  public async Task GetByIdsAsync_OnlyUnknownIds_ReturnsEmpty()
  {
    await AddRootAsync();

    Assert.Empty(await _repository.GetByIdsAsync([Identity.FromGuid(Guid.NewGuid())], TestContext.Current.CancellationToken));
  }

  [Fact]
  public async Task GetByIdsAsync_NoIds_ReturnsEmpty()
  {
    await AddRootAsync();

    Assert.Empty(await _repository.GetByIdsAsync([], TestContext.Current.CancellationToken));
  }

  public void Dispose() => _database.Dispose();

  private async Task<Sheet> AddRootAsync()
  {
    Sheet root = Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), ++_lastNumber, _sourceFile.Id, 0, UploadedAt, Uploader);
    await _repository.AddAsync(root);
    return root;
  }

  private async Task AddPageTextAsync(int sourceIndex, string text)
  {
    _database.Context.PageTexts.Add(PageText.Create(_sourceFile.Id, sourceIndex, text));
    await _database.Context.SaveChangesAsync();
  }

  private async Task<Sheet> AddChildAsync(Sheet root, int sequenceNumber)
  {
    Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), root, sequenceNumber, _sourceFile.Id, sequenceNumber, UploadedAt, Uploader);
    await _repository.AddAsync(child);
    return child;
  }
}