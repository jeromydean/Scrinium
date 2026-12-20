using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class SheetTests
{
  private static readonly Identity SourceFileId = Identity.FromGuid(Guid.NewGuid());
  private static readonly DateTimeOffset UploadedAt = new(2026, 12, 19, 9, 30, 0, TimeSpan.Zero);
  private const string Uploader = "alice";

  [Fact]
  public void CreateRoot_ValidInputs_CreatesRootAtPositionZero()
  {
    Identity id = Identity.FromGuid(Guid.NewGuid());

    Sheet root = Sheet.CreateRoot(id, 10423, SourceFileId, 0, UploadedAt, Uploader);

    Assert.Equal(id, root.Id);
    Assert.Null(root.ParentSheetId);
    Assert.True(root.IsRoot);
    Assert.False(root.IsChild);
    Assert.Equal(0, root.SequenceNumber);
    Assert.Equal(SourceFileId, root.SourceFileId);
    Assert.Equal(0, root.SourceIndex);
    Assert.Equal(10423, root.DocumentNumber);
    Assert.Equal(UploadedAt, root.UploadedAt);
    Assert.Equal(Uploader, root.UploadedBy);
    Assert.Equal(id, root.RootId);
    Assert.Empty(root.AllowedAccessTokens);
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public void CreateRoot_DocumentNumberBelowOne_ThrowsArgumentOutOfRangeException(long documentNumber)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), documentNumber, SourceFileId, 0, UploadedAt, Uploader));
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  [InlineData(null)]
  public void CreateRoot_BlankUploadedBy_ThrowsArgumentException(string? uploadedBy)
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentException>(() => Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, SourceFileId, 0, UploadedAt, uploadedBy!));
  }

  [Fact]
  public void CreateRoot_UploadedByAtMaxLength_IsAccepted()
  {
    string uploadedBy = new('a', Sheet.MaxUploadedByLength);

    Sheet root = Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, SourceFileId, 0, UploadedAt, uploadedBy);

    Assert.Equal(uploadedBy, root.UploadedBy);
  }

  [Fact]
  public void CreateRoot_UploadedByTooLong_ThrowsArgumentException()
  {
    string uploadedBy = new('a', Sheet.MaxUploadedByLength + 1);

    Assert.Throws<ArgumentException>(() => Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, SourceFileId, 0, UploadedAt, uploadedBy));
  }

  [Fact]
  public void CreateRoot_NegativeSourceIndex_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, SourceFileId, -1, UploadedAt, Uploader));
  }

  [Fact]
  public void CreateRoot_NullIds_ThrowArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clauses.
    Assert.Throws<ArgumentNullException>(() => Sheet.CreateRoot(null!, 1, SourceFileId, 0, UploadedAt, Uploader));
    Assert.Throws<ArgumentNullException>(() => Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, null!, 0, UploadedAt, Uploader));
  }

  [Fact]
  public void CreateChild_ValidInputs_PointsAtRoot()
  {
    Sheet root = CreateRoot();
    Identity id = Identity.FromGuid(Guid.NewGuid());

    Sheet child = Sheet.CreateChild(id, root, 1, SourceFileId, 1, UploadedAt, Uploader);

    Assert.Equal(id, child.Id);
    Assert.Equal(root.Id, child.ParentSheetId);
    Assert.True(child.IsChild);
    Assert.False(child.IsRoot);
    Assert.Equal(1, child.SequenceNumber);
    Assert.Equal(1, child.SourceIndex);
    Assert.Null(child.DocumentNumber);
    Assert.Equal(UploadedAt, child.UploadedAt);
    Assert.Equal(Uploader, child.UploadedBy);
    Assert.Equal(root.Id, child.RootId);
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public void CreateChild_BlankUploadedBy_ThrowsArgumentException(string uploadedBy)
  {
    Assert.Throws<ArgumentException>(() => Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), CreateRoot(), 1, SourceFileId, 1, UploadedAt, uploadedBy));
  }

  [Fact]
  public void CreateChild_UploadedByTooLong_ThrowsArgumentException()
  {
    string uploadedBy = new('a', Sheet.MaxUploadedByLength + 1);

    Assert.Throws<ArgumentException>(() => Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), CreateRoot(), 1, SourceFileId, 1, UploadedAt, uploadedBy));
  }

  [Fact]
  public void CreateChild_ParentIsChild_ThrowsArgumentException()
  {
    Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), CreateRoot(), 1, SourceFileId, 1, UploadedAt, Uploader);

    Assert.Throws<ArgumentException>(() => Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), child, 2, SourceFileId, 2, UploadedAt, Uploader));
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public void CreateChild_SequenceNumberBelowOne_ThrowsArgumentOutOfRangeException(int sequenceNumber)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), CreateRoot(), sequenceNumber, SourceFileId, 1, UploadedAt, Uploader));
  }

  [Fact]
  public void CreateChild_NegativeSourceIndex_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), CreateRoot(), 1, SourceFileId, -1, UploadedAt, Uploader));
  }

  [Fact]
  public void CreateChild_NullRoot_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), null!, 1, SourceFileId, 1, UploadedAt, Uploader));
  }

  [Fact]
  public void Promote_Child_BecomesRootAtPositionZero()
  {
    Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), CreateRoot(), 3, SourceFileId, 3, UploadedAt, Uploader);

    child.Promote(77);

    Assert.True(child.IsRoot);
    Assert.Null(child.ParentSheetId);
    Assert.Equal(0, child.SequenceNumber);
    Assert.Equal(child.Id, child.RootId);
  }

  [Fact]
  public void Promote_SetsDocumentNumber()
  {
    Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), CreateRoot(), 1, SourceFileId, 1, UploadedAt, Uploader);

    child.Promote(77);

    Assert.Equal(77, child.DocumentNumber);
  }

  [Fact]
  public void Promote_Root_ThrowsInvalidOperationException()
  {
    Assert.Throws<InvalidOperationException>(() => CreateRoot().Promote(2));
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public void Promote_DocumentNumberBelowOne_ThrowsArgumentOutOfRangeException(long documentNumber)
  {
    Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), CreateRoot(), 1, SourceFileId, 1, UploadedAt, Uploader);

    Assert.Throws<ArgumentOutOfRangeException>(() => child.Promote(documentNumber));
  }

  [Fact]
  public void Demote_Root_BecomesChildAndDropsTokens()
  {
    Sheet newRoot = CreateRoot();
    Sheet sheet = CreateRoot();
    sheet.SetAllowedAccessTokens(["user_alice"]);

    sheet.Demote(newRoot, 4);

    Assert.True(sheet.IsChild);
    Assert.Equal(newRoot.Id, sheet.ParentSheetId);
    Assert.Equal(4, sheet.SequenceNumber);
    Assert.Empty(sheet.AllowedAccessTokens);
  }

  [Fact]
  public void Demote_ClearsDocumentNumber()
  {
    Sheet sheet = CreateRoot();

    sheet.Demote(CreateRoot(), 1);

    Assert.Null(sheet.DocumentNumber);
  }

  [Fact]
  public void Demote_Child_ThrowsInvalidOperationException()
  {
    Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), CreateRoot(), 1, SourceFileId, 1, UploadedAt, Uploader);

    Assert.Throws<InvalidOperationException>(() => child.Demote(CreateRoot(), 1));
  }

  [Fact]
  public void Demote_UnderItself_ThrowsArgumentException()
  {
    Sheet root = CreateRoot();

    Assert.Throws<ArgumentException>(() => root.Demote(root, 1));
  }

  [Fact]
  public void Demote_NewParentIsChild_ThrowsArgumentException()
  {
    Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), CreateRoot(), 1, SourceFileId, 1, UploadedAt, Uploader);

    Assert.Throws<ArgumentException>(() => CreateRoot().Demote(child, 1));
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public void Demote_SequenceNumberBelowOne_ThrowsArgumentOutOfRangeException(int sequenceNumber)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => CreateRoot().Demote(CreateRoot(), sequenceNumber));
  }

  [Fact]
  public void PromoteThenDemote_Always_KeepsSourceFileAndIndex()
  {
    Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), CreateRoot(), 2, SourceFileId, 5, UploadedAt, Uploader);

    child.Promote(9);
    child.Demote(CreateRoot(), 7);

    Assert.Equal(SourceFileId, child.SourceFileId);
    Assert.Equal(5, child.SourceIndex);
  }

  [Fact]
  public void PromoteDemoteAndMove_Always_KeepUploadFacts()
  {
    Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), CreateRoot(), 2, SourceFileId, 5, UploadedAt, Uploader);

    child.Promote(9);
    Assert.Equal((UploadedAt, Uploader), (child.UploadedAt, child.UploadedBy));

    child.Demote(CreateRoot(), 7);
    Assert.Equal((UploadedAt, Uploader), (child.UploadedAt, child.UploadedBy));

    child.MoveTo(3);
    Assert.Equal((UploadedAt, Uploader), (child.UploadedAt, child.UploadedBy));
  }

  [Fact]
  public void MoveTo_Child_ChangesSequenceNumber()
  {
    Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), CreateRoot(), 3, SourceFileId, 3, UploadedAt, Uploader);

    child.MoveTo(2);

    Assert.Equal(2, child.SequenceNumber);
  }

  [Fact]
  public void MoveTo_Root_ThrowsInvalidOperationException()
  {
    Assert.Throws<InvalidOperationException>(() => CreateRoot().MoveTo(1));
  }

  [Fact]
  public void MoveTo_BelowOne_ThrowsArgumentOutOfRangeException()
  {
    Sheet child = Sheet.CreateChild(Identity.FromGuid(Guid.NewGuid()), CreateRoot(), 1, SourceFileId, 1, UploadedAt, Uploader);

    Assert.Throws<ArgumentOutOfRangeException>(() => child.MoveTo(0));
  }

  [Fact]
  public void SetAllowedAccessTokens_Tokens_StoresCopy()
  {
    Sheet root = CreateRoot();
    List<string> tokens = ["user_alice"];

    root.SetAllowedAccessTokens(tokens);
    tokens.Add("user_mallory");

    Assert.Equal(["user_alice"], root.AllowedAccessTokens);
  }

  [Theory]
  [InlineData("Invoice total 42")]
  [InlineData("")]
  public void SetPageText_Text_StoresIt(string text)
  {
    Sheet root = CreateRoot();

    root.SetPageText(text);

    Assert.Equal(text, root.PageText);
  }

  [Fact]
  public void SetPageText_Null_ClearsIt()
  {
    Sheet root = CreateRoot();
    root.SetPageText("old");

    root.SetPageText(null);

    Assert.Null(root.PageText);
  }

  [Fact]
  public void SetPageText_NewSheet_IsNullUntilSet()
  {
    Assert.Null(CreateRoot().PageText);
  }

  private static Sheet CreateRoot() => Sheet.CreateRoot(Identity.FromGuid(Guid.NewGuid()), 1, SourceFileId, 0, UploadedAt, Uploader);
}