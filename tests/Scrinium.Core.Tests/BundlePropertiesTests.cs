using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Core.Tests;

// POC-5 slice 2: a person's change to a bundle's title and type, its version and who changed it.
public sealed class BundlePropertiesTests
{
  private static readonly DateTimeOffset CreatedAt = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
  private static readonly DateTimeOffset ChangedAt = CreatedAt.AddHours(1);
  private static readonly Identity Contract = Identity.FromGuid(new Guid("d0c70000-0000-4000-8000-000000000001"));
  private static readonly Identity Invoice = Identity.FromGuid(new Guid("d0c70000-0000-4000-8000-000000000002"));

  [Fact]
  public void Create_NewBundle_HasVersionOneAndNoProperties()
  {
    Bundle bundle = NewBundle();

    Assert.Equal((1L, (string?)null, (Identity?)null, (DateTimeOffset?)null, (Identity?)null), (bundle.PropertiesVersion, bundle.Title, bundle.DocumentTypeId, bundle.PropertiesChangedAt, bundle.PropertiesChangedBy));
    Assert.Empty(bundle.TagIds);
  }

  [Fact]
  public void ChangeProperties_TitleAndType_SetsBothBumpsTheVersionOnceAndRecordsWhoAndWhen()
  {
    Bundle bundle = NewBundle();

    IReadOnlyList<PropertyChange> changes = bundle.ChangeProperties(new BundlePropertiesChange(true, "  Signed lease ", true, Contract), ChangedAt, TestPrincipals.Bob);

    Assert.Equal([new PropertyChange("title", null, "Signed lease"), new PropertyChange("documentType", null, Contract.ToString())], changes);
    Assert.Equal(("Signed lease", (Identity?)Contract, 2L, (DateTimeOffset?)ChangedAt, (Identity?)TestPrincipals.Bob), (bundle.Title, bundle.DocumentTypeId, bundle.PropertiesVersion, bundle.PropertiesChangedAt, bundle.PropertiesChangedBy));
  }

  [Fact]
  public void ChangeProperties_SameValues_ChangesNothingAndKeepsTheVersion()
  {
    Bundle bundle = NewBundle();
    bundle.ChangeProperties(new BundlePropertiesChange(true, "Signed lease", true, Contract), ChangedAt, TestPrincipals.Bob);

    IReadOnlyList<PropertyChange> changes = bundle.ChangeProperties(new BundlePropertiesChange(true, " Signed lease ", true, Contract), ChangedAt.AddHours(1), TestPrincipals.Carol);

    Assert.Empty(changes);
    Assert.Equal((2L, (Identity?)TestPrincipals.Bob), (bundle.PropertiesVersion, bundle.PropertiesChangedBy));
  }

  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("  ")]
  public void ChangeProperties_BlankTitle_ClearsIt(string? title)
  {
    Bundle bundle = NewBundle();
    bundle.ChangeProperties(BundlePropertiesChange.OfTitle("Signed lease"), ChangedAt, TestPrincipals.Bob);

    IReadOnlyList<PropertyChange> changes = bundle.ChangeProperties(BundlePropertiesChange.OfTitle(title), ChangedAt, TestPrincipals.Bob);

    Assert.Equal([new PropertyChange("title", "Signed lease", null)], changes);
    Assert.Null(bundle.Title);
  }

  [Fact]
  public void ChangeProperties_TypeOnly_LeavesTheTitleAlone()
  {
    Bundle bundle = NewBundle();
    bundle.ChangeProperties(new BundlePropertiesChange(true, "Signed lease", true, Contract), ChangedAt, TestPrincipals.Bob);

    IReadOnlyList<PropertyChange> changes = bundle.ChangeProperties(BundlePropertiesChange.OfDocumentType(Invoice), ChangedAt, TestPrincipals.Bob);

    Assert.Equal([new PropertyChange("documentType", Contract.ToString(), Invoice.ToString())], changes);
    Assert.Equal("Signed lease", bundle.Title);
  }

  [Fact]
  public void ChangeProperties_StatusAssigneeAndDates_SetsThemWithOneVersionAndTheirOldAndNewValues()
  {
    Bundle bundle = NewBundle();
    BundlePropertiesChange change = BundlePropertiesChange.OfStatus(Invoice) with
    {
      SetsAssignedTo = true,
      AssignedToId = TestPrincipals.Carol,
      SetsDocumentDate = true,
      DocumentDate = new DateOnly(2026, 11, 2),
      SetsDueDate = true,
      DueDate = new DateOnly(2026, 12, 2),
      SetsExpiresDate = true,
      ExpiresDate = new DateOnly(2027, 11, 2),
    };

    IReadOnlyList<PropertyChange> changes = bundle.ChangeProperties(change, ChangedAt, TestPrincipals.Bob);

    Assert.Equal(
      [
        new PropertyChange("status", null, Invoice.ToString()),
        new PropertyChange("assignedTo", null, TestPrincipals.Carol.ToString()),
        new PropertyChange("documentDate", null, "2026-11-02"),
        new PropertyChange("dueDate", null, "2026-12-02"),
        new PropertyChange("expiresDate", null, "2027-11-02"),
      ],
      changes);
    Assert.Equal((2L, (DateTimeOffset?)ChangedAt), (bundle.PropertiesVersion, bundle.StatusChangedAt));
    Assert.Equal([new PropertyChange("dueDate", "2026-12-02", null)], bundle.ChangeProperties(BundlePropertiesChange.Nothing with { SetsDueDate = true }, ChangedAt, TestPrincipals.Bob));
    Assert.Null(bundle.DueDate);
  }

  [Fact]
  public void ChangeProperties_SameStatusLater_KeepsWhenItChanged()
  {
    Bundle bundle = NewBundle();
    bundle.ChangeProperties(BundlePropertiesChange.OfStatus(Invoice), ChangedAt, TestPrincipals.Bob);

    Assert.Empty(bundle.ChangeProperties(BundlePropertiesChange.OfStatus(Invoice), ChangedAt.AddDays(1), TestPrincipals.Bob));
    Assert.Equal(ChangedAt, bundle.StatusChangedAt);
  }

  [Fact]
  public void ChangeProperties_TooLongTitle_ThrowsArgumentExceptionAndChangesNothing()
  {
    Bundle bundle = NewBundle();

    Assert.Throws<ArgumentException>(() => bundle.ChangeProperties(BundlePropertiesChange.OfTitle(new string('a', 201)), ChangedAt, TestPrincipals.Bob));
    Assert.Equal((1L, (string?)null), (bundle.PropertiesVersion, bundle.Title));
  }

  [Fact]
  public void SetDocumentType_ForANewBundle_DoesNotCountAsAChange()
  {
    Bundle bundle = NewBundle();

    bundle.SetDocumentType(Contract);

    Assert.Equal(((Identity?)Contract, 1L, (Identity?)null), (bundle.DocumentTypeId, bundle.PropertiesVersion, bundle.PropertiesChangedBy));
  }

  [Fact]
  public void SetTags_Duplicates_KeepsEachOnce()
  {
    Bundle bundle = NewBundle();

    bundle.SetTags([Contract, Contract, Invoice]);

    Assert.Equal([Contract, Invoice], bundle.TagIds);
  }

  [Fact]
  public void BundlePropertiesOf_Bundle_CopiesTheProperties()
  {
    Bundle bundle = NewBundle();
    bundle.ChangeProperties(new BundlePropertiesChange(true, "Signed lease", true, Contract), ChangedAt, TestPrincipals.Bob);
    bundle.SetTags([Invoice]);

    BundleProperties properties = BundleProperties.Of(bundle);

    Assert.Equal((2L, "Signed lease", (Identity?)Contract, (DateTimeOffset?)ChangedAt, (Identity?)TestPrincipals.Bob), (properties.Version, properties.Title, properties.DocumentTypeId, properties.ChangedAt, properties.ChangedBy));
    Assert.Equal([Invoice], properties.TagIds);
  }

  [Fact]
  public void IsEmpty_NoFieldSet_IsTrue()
  {
    Assert.True(new BundlePropertiesChange(false, "ignored", false, Contract).IsEmpty);
    Assert.False(BundlePropertiesChange.OfTitle(null).IsEmpty);
  }

  private static Bundle NewBundle() => Bundle.Create(Identity.FromGuid(Guid.NewGuid()), 10423, CreatedAt, TestPrincipals.Alice);
}