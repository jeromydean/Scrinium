using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public class SheetTests
{
  private static readonly Identity SourceFileId = Identity.New();

  [Fact]
  public void CreateRoot_ValidInputs_CreatesRootAtPositionZero()
  {
    Identity id = Identity.New();

    Sheet root = Sheet.CreateRoot(id, "Invoice.pdf", SourceFileId, 0);

    Assert.Equal(id, root.Id);
    Assert.Null(root.ParentSheetId);
    Assert.True(root.IsRoot);
    Assert.False(root.IsChild);
    Assert.Equal(0, root.SequenceNumber);
    Assert.Equal(SourceFileId, root.SourceFileId);
    Assert.Equal(0, root.SourceIndex);
    Assert.Equal("Invoice.pdf", root.Name);
    Assert.Equal(id, root.RootId);
    Assert.Empty(root.AllowedAccessTokens);
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  [InlineData(null)]
  public void CreateRoot_BlankName_ThrowsArgumentException(string? name)
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentException>(() => Sheet.CreateRoot(Identity.New(), name!, SourceFileId, 0));
  }

  [Fact]
  public void CreateRoot_NameAtMaxLength_IsAccepted()
  {
    string name = new('a', Sheet.MaxNameLength);

    Sheet root = Sheet.CreateRoot(Identity.New(), name, SourceFileId, 0);

    Assert.Equal(name, root.Name);
  }

  [Fact]
  public void CreateRoot_NameTooLong_ThrowsArgumentException()
  {
    string name = new('a', Sheet.MaxNameLength + 1);

    Assert.Throws<ArgumentException>(() => Sheet.CreateRoot(Identity.New(), name, SourceFileId, 0));
  }

  [Fact]
  public void CreateRoot_NegativeSourceIndex_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Sheet.CreateRoot(Identity.New(), "Root", SourceFileId, -1));
  }

  [Fact]
  public void CreateRoot_NullIds_ThrowArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clauses.
    Assert.Throws<ArgumentNullException>(() => Sheet.CreateRoot(null!, "Root", SourceFileId, 0));
    Assert.Throws<ArgumentNullException>(() => Sheet.CreateRoot(Identity.New(), "Root", null!, 0));
  }

  [Fact]
  public void CreateChild_ValidInputs_PointsAtRoot()
  {
    Sheet root = CreateRoot();
    Identity id = Identity.New();

    Sheet child = Sheet.CreateChild(id, root, 1, SourceFileId, 1);

    Assert.Equal(id, child.Id);
    Assert.Equal(root.Id, child.ParentSheetId);
    Assert.True(child.IsChild);
    Assert.False(child.IsRoot);
    Assert.Equal(1, child.SequenceNumber);
    Assert.Equal(1, child.SourceIndex);
    Assert.Null(child.Name);
    Assert.Equal(root.Id, child.RootId);
  }

  [Fact]
  public void CreateChild_ParentIsChild_ThrowsArgumentException()
  {
    Sheet child = Sheet.CreateChild(Identity.New(), CreateRoot(), 1, SourceFileId, 1);

    Assert.Throws<ArgumentException>(() => Sheet.CreateChild(Identity.New(), child, 2, SourceFileId, 2));
  }

  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public void CreateChild_SequenceNumberBelowOne_ThrowsArgumentOutOfRangeException(int sequenceNumber)
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Sheet.CreateChild(Identity.New(), CreateRoot(), sequenceNumber, SourceFileId, 1));
  }

  [Fact]
  public void CreateChild_NegativeSourceIndex_ThrowsArgumentOutOfRangeException()
  {
    Assert.Throws<ArgumentOutOfRangeException>(() => Sheet.CreateChild(Identity.New(), CreateRoot(), 1, SourceFileId, -1));
  }

  [Fact]
  public void CreateChild_NullRoot_ThrowsArgumentNullException()
  {
    // null! deliberately violates the contract to test the guard clause.
    Assert.Throws<ArgumentNullException>(() => Sheet.CreateChild(Identity.New(), null!, 1, SourceFileId, 1));
  }

  [Fact]
  public void Promote_Child_BecomesNamedRootAtPositionZero()
  {
    Sheet child = Sheet.CreateChild(Identity.New(), CreateRoot(), 3, SourceFileId, 3);

    child.Promote("Split off");

    Assert.True(child.IsRoot);
    Assert.Null(child.ParentSheetId);
    Assert.Equal(0, child.SequenceNumber);
    Assert.Equal("Split off", child.Name);
    Assert.Equal(child.Id, child.RootId);
  }

  [Fact]
  public void Promote_Root_ThrowsInvalidOperationException()
  {
    Assert.Throws<InvalidOperationException>(() => CreateRoot().Promote("Again"));
  }

  [Theory]
  [InlineData("")]
  [InlineData(" ")]
  public void Promote_BlankName_ThrowsArgumentException(string name)
  {
    Sheet child = Sheet.CreateChild(Identity.New(), CreateRoot(), 1, SourceFileId, 1);

    Assert.Throws<ArgumentException>(() => child.Promote(name));
  }

  [Fact]
  public void Demote_Root_BecomesChildAndDropsNameAndTokens()
  {
    Sheet newRoot = CreateRoot();
    Sheet sheet = CreateRoot();
    sheet.SetAllowedAccessTokens(["user_alice"]);

    sheet.Demote(newRoot, 4);

    Assert.True(sheet.IsChild);
    Assert.Equal(newRoot.Id, sheet.ParentSheetId);
    Assert.Equal(4, sheet.SequenceNumber);
    Assert.Null(sheet.Name);
    Assert.Empty(sheet.AllowedAccessTokens);
  }

  [Fact]
  public void Demote_Child_ThrowsInvalidOperationException()
  {
    Sheet child = Sheet.CreateChild(Identity.New(), CreateRoot(), 1, SourceFileId, 1);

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
    Sheet child = Sheet.CreateChild(Identity.New(), CreateRoot(), 1, SourceFileId, 1);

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
    Sheet child = Sheet.CreateChild(Identity.New(), CreateRoot(), 2, SourceFileId, 5);

    child.Promote("Own bundle");
    child.Demote(CreateRoot(), 7);

    Assert.Equal(SourceFileId, child.SourceFileId);
    Assert.Equal(5, child.SourceIndex);
  }

  [Fact]
  public void MoveTo_Child_ChangesSequenceNumber()
  {
    Sheet child = Sheet.CreateChild(Identity.New(), CreateRoot(), 3, SourceFileId, 3);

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
    Sheet child = Sheet.CreateChild(Identity.New(), CreateRoot(), 1, SourceFileId, 1);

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

  private static Sheet CreateRoot() => Sheet.CreateRoot(Identity.New(), "Root", SourceFileId, 0);
}