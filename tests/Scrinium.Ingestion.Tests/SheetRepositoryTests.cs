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

  public SheetRepositoryTests()
  {
    _aclRepository = new AclRepository(_database.Context);
    _repository = new SheetRepository(_database.Context, _aclRepository);
    _sourceFile = SourceFile.CreateOriginal(Identity.New(), "blob", "a.pdf", ContentTypes.Pdf, 10, new string('a', SourceFile.ContentHashLength), 5);
    _database.Context.SourceFiles.Add(_sourceFile);
    _database.Context.SaveChanges();
  }

  [Fact]
  public async Task GetByIdAsync_Root_ReturnsSheetWithItsAclTokens()
  {
    Sheet root = await AddRootAsync();
    await _aclRepository.AddAsync(root.Id, ["user_alice", "role_admin"]);
    _database.Context.ChangeTracker.Clear();

    Sheet? loaded = await _repository.GetByIdAsync(root.Id);

    Assert.NotNull(loaded);
    Assert.True(loaded.IsRoot);
    Assert.Equal("Root", loaded.Name);
    Assert.Equal(_sourceFile.Id, loaded.SourceFileId);
    Assert.Equal(["role_admin", "user_alice"], loaded.AllowedAccessTokens.Order());
  }

  [Fact]
  public async Task GetByIdAsync_Child_ReturnsSheetWithoutTokens()
  {
    Sheet root = await AddRootAsync();
    await _aclRepository.AddAsync(root.Id, ["user_alice"]);
    Sheet child = await AddChildAsync(root, 1);
    _database.Context.ChangeTracker.Clear();

    Sheet? loaded = await _repository.GetByIdAsync(child.Id);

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

    Sheet? loaded = await _repository.GetByIdAsync(root.Id);

    Assert.NotNull(loaded);
    Assert.Equal(text, loaded.PageText);
  }

  [Fact]
  public async Task GetByIdAsync_PageWithoutTextRow_LeavesPageTextNull()
  {
    Sheet root = await AddRootAsync();
    await AddPageTextAsync(1, "Another page");
    _database.Context.ChangeTracker.Clear();

    Sheet? loaded = await _repository.GetByIdAsync(root.Id);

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

    IReadOnlyList<Sheet> children = await _repository.GetChildrenAsync(root.Id);

    Assert.Equal([first.Id, second.Id], children.Select(c => c.Id));
    Assert.Equal(["Page one", null], children.Select(c => c.PageText));
  }

  [Fact]
  public async Task GetByIdAsync_Unknown_ReturnsNull()
  {
    Assert.Null(await _repository.GetByIdAsync(Identity.New()));
  }

  [Fact]
  public async Task GetChildrenAsync_ChildrenAddedOutOfOrder_ReturnsThemBySequenceNumber()
  {
    Sheet root = await AddRootAsync();
    Sheet second = await AddChildAsync(root, 2);
    Sheet first = await AddChildAsync(root, 1);
    await AddChildAsync(await AddRootAsync(), 1);

    IReadOnlyList<Sheet> children = await _repository.GetChildrenAsync(root.Id);

    Assert.Equal([first.Id, second.Id], children.Select(c => c.Id));
  }

  [Fact]
  public async Task GetChildrenAsync_RootWithoutChildren_ReturnsEmpty()
  {
    Sheet root = await AddRootAsync();

    Assert.Empty(await _repository.GetChildrenAsync(root.Id));
  }

  [Fact]
  public async Task HasChildrenAsync_WithAndWithoutChildren_ReportsCorrectly()
  {
    Sheet parent = await AddRootAsync();
    Sheet lonely = await AddRootAsync();
    await AddChildAsync(parent, 1);

    Assert.True(await _repository.HasChildrenAsync(parent.Id));
    Assert.False(await _repository.HasChildrenAsync(lonely.Id));
  }

  [Fact]
  public async Task GetNextSequenceNumberAsync_NoChildren_ReturnsOne()
  {
    Sheet root = await AddRootAsync();

    Assert.Equal(1, await _repository.GetNextSequenceNumberAsync(root.Id));
  }

  [Fact]
  public async Task GetNextSequenceNumberAsync_WithChildren_ReturnsOneAfterTheLast()
  {
    Sheet root = await AddRootAsync();
    await AddChildAsync(root, 1);
    await AddChildAsync(root, 4);

    Assert.Equal(5, await _repository.GetNextSequenceNumberAsync(root.Id));
  }

  [Fact]
  public async Task UpdateAsync_PromotedChild_PersistsAsRoot()
  {
    Sheet root = await AddRootAsync();
    Sheet child = await AddChildAsync(root, 1);

    child.Promote("Promoted");
    await _repository.UpdateAsync(child);
    _database.Context.ChangeTracker.Clear();

    Sheet stored = await _database.Context.Sheets.SingleAsync(s => s.Id == child.Id);
    Assert.Null(stored.ParentSheetId);
    Assert.Equal(0, stored.SequenceNumber);
    Assert.Equal("Promoted", stored.Name);
  }

  [Fact]
  public async Task UpdateAsync_DemotedRoot_PersistsAsChild()
  {
    Sheet newRoot = await AddRootAsync();
    Sheet sheet = await AddRootAsync();

    sheet.Demote(newRoot, 3);
    await _repository.UpdateAsync(sheet);
    _database.Context.ChangeTracker.Clear();

    Sheet stored = await _database.Context.Sheets.SingleAsync(s => s.Id == sheet.Id);
    Assert.Equal(newRoot.Id, stored.ParentSheetId);
    Assert.Equal(3, stored.SequenceNumber);
    Assert.Null(stored.Name);
  }

  [Fact]
  public async Task AddAsync_ChildOfUnknownRoot_IsRejectedByForeignKey()
  {
    Sheet unsavedRoot = Sheet.CreateRoot(Identity.New(), "Not saved", _sourceFile.Id, 0);
    Sheet orphan = Sheet.CreateChild(Identity.New(), unsavedRoot, 1, _sourceFile.Id, 1);

    await Assert.ThrowsAsync<DbUpdateException>(() => _repository.AddAsync(orphan));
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

    Assert.Single(await _repository.GetChildrenAsync(first.Id));
    Assert.Single(await _repository.GetChildrenAsync(second.Id));
  }

  [Fact]
  public async Task RemoveAllAsync_Resource_RemovesOnlyItsAclRows()
  {
    Identity resource = Identity.New();
    Identity other = Identity.New();
    await _aclRepository.AddAsync(resource, ["user_alice", "role_admin"]);
    await _aclRepository.AddAsync(other, ["user_bob"]);

    await _aclRepository.RemoveAllAsync(resource);

    Assert.Empty(await _aclRepository.GetTokensForResourceAsync(resource));
    Assert.Equal(["user_bob"], await _aclRepository.GetTokensForResourceAsync(other));
  }

  public void Dispose() => _database.Dispose();

  private async Task<Sheet> AddRootAsync()
  {
    Sheet root = Sheet.CreateRoot(Identity.New(), "Root", _sourceFile.Id, 0);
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
    Sheet child = Sheet.CreateChild(Identity.New(), root, sequenceNumber, _sourceFile.Id, sequenceNumber);
    await _repository.AddAsync(child);
    return child;
  }
}