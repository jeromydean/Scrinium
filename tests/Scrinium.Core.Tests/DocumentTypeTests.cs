using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

public sealed class DocumentTypeTests
{
  private static readonly Identity TypeId = Identity.FromGuid(new Guid("d0c70000-0000-4000-8000-000000000001"));
  private static readonly DateTimeOffset At = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

  [Fact]
  public void Create_ValidValues_TrimsAndSetsTheKey()
  {
    DocumentType type = DocumentType.Create(TypeId, " Contract ", null, At, TestPrincipals.Alice);

    Assert.Equal(("Contract", "CONTRACT", (string?)null, false), (type.Name, type.NameKey, type.Description, type.IsArchived));
  }

  [Fact]
  public void Change_TooLongName_ThrowsArgumentExceptionAndKeepsTheOldName()
  {
    DocumentType type = DocumentType.Create(TypeId, "Contract", null, At, TestPrincipals.Alice);

    Assert.Throws<ArgumentException>(() => type.Change(new string('a', 81), null));
    Assert.Equal("Contract", type.Name);
  }

  [Fact]
  public void Archive_Type_MarksItArchived()
  {
    DocumentType type = DocumentType.Create(TypeId, "Contract", null, At, TestPrincipals.Alice);

    type.Archive(At);

    Assert.Equal(At, type.ArchivedAt);
    Assert.True(type.IsArchived);
  }
}