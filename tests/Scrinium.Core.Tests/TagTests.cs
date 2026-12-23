using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class TagTests
{
  private static readonly Identity TagId = Identity.FromGuid(new Guid("7a900000-0000-4000-8000-000000000001"));
  private static readonly DateTimeOffset At = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  [Fact]
  public void Create_ValidValues_TrimsAndSetsTheKey()
  {
    Tag tag = Tag.Create(TagId, "  Finance ", TagColor.Teal, "  Money matters ", At, TestPrincipals.Alice);

    Assert.Equal(("Finance", "FINANCE", TagColor.Teal, "Money matters", At, TestPrincipals.Alice, false), (tag.Name, tag.NameKey, tag.Color, tag.Description, tag.CreatedAt, tag.CreatedBy, tag.IsArchived));
  }

  [Theory]
  [InlineData(TagKind.Tag, false)]
  [InlineData(TagKind.Access, true)]
  public void Create_Kind_IsKept(TagKind kind, bool isAccess)
  {
    Tag tag = Tag.Create(TagId, "Coding", TagColor.Teal, null, At, TestPrincipals.Alice, kind);

    Assert.Equal((kind, isAccess), (tag.Kind, tag.IsAccess));
  }

  [Fact]
  public void Create_NoKind_IsATag()
  {
    Assert.Equal(TagKind.Tag, Tag.Create(TagId, "Finance", TagColor.Blue, null, At, TestPrincipals.Alice).Kind);
  }

  [Fact]
  public void Create_UnknownKind_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => Tag.Create(TagId, "Finance", TagColor.Blue, null, At, TestPrincipals.Alice, (TagKind)9));
  }

  [Fact]
  public void Create_BlankDescription_StoresNull()
  {
    Assert.Null(Tag.Create(TagId, "Finance", TagColor.Blue, "  ", At, TestPrincipals.Alice).Description);
  }

  [Theory]
  [InlineData("")]
  [InlineData("Line\nbreak")]
  public void Create_InvalidName_ThrowsArgumentException(string name)
  {
    Assert.Throws<ArgumentException>(() => Tag.Create(TagId, name, TagColor.Blue, null, At, TestPrincipals.Alice));
  }

  [Fact]
  public void Create_ColourOutsideThePalette_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => Tag.Create(TagId, "Finance", (TagColor)99, null, At, TestPrincipals.Alice));
  }

  [Fact]
  public void ArchiveAndRestore_Tag_KeepTheFirstArchiveDateAndClearIt()
  {
    Tag tag = Tag.Create(TagId, "Finance", TagColor.Blue, null, At, TestPrincipals.Alice);

    tag.Archive(At.AddDays(1));
    tag.Archive(At.AddDays(2));
    DateTimeOffset? archivedAt = tag.ArchivedAt;
    tag.Restore();

    Assert.Equal(At.AddDays(1), archivedAt);
    Assert.False(tag.IsArchived);
  }
}