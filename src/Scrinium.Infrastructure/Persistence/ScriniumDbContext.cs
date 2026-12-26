using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Audit;
using Scrinium.Core.Health;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Metadata;
using Scrinium.Core.Models;
using Scrinium.Core.Search;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence;

public class ScriniumDbContext : DbContext
{
  public DbSet<Bundle> Bundles => Set<Bundle>();
  public DbSet<Sheet> Sheets => Set<Sheet>();
  public DbSet<SourceFile> SourceFiles => Set<SourceFile>();
  public DbSet<PageText> PageTexts => Set<PageText>();
  public DbSet<PageBarcode> PageBarcodes => Set<PageBarcode>();
  public DbSet<SourceFileMetadata> SourceFileMetadata => Set<SourceFileMetadata>();
  public DbSet<Tag> Tags => Set<Tag>();
  public DbSet<DocumentType> DocumentTypes => Set<DocumentType>();
  public DbSet<Status> Statuses => Set<Status>();
  public DbSet<DocumentTypeStatus> DocumentTypeStatuses => Set<DocumentTypeStatus>();
  public DbSet<BundleTag> BundleTags => Set<BundleTag>();
  public DbSet<AccessTagGrant> AccessTagGrants => Set<AccessTagGrant>();
  public DbSet<AccessTagDelegationEntry> AccessTagDelegations => Set<AccessTagDelegationEntry>();
  public DbSet<Principal> Principals => Set<Principal>();
  public DbSet<Membership> Memberships => Set<Membership>();
  public DbSet<RoleMapping> RoleMappings => Set<RoleMapping>();
  public DbSet<Acl> Acls => Set<Acl>();
  public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
  public DbSet<OutboxDelivery> OutboxDeliveries => Set<OutboxDelivery>();
  public DbSet<IngestionJobEvent> IngestionJobEvents => Set<IngestionJobEvent>();
  public DbSet<IngestionJob> IngestionJobs => Set<IngestionJob>();
  public DbSet<RenditionRequest> RenditionRequests => Set<RenditionRequest>();
  public DbSet<ServiceHeartbeat> ServiceHeartbeats => Set<ServiceHeartbeat>();
  public DbSet<SearchIndexRebuild> SearchIndexRebuilds => Set<SearchIndexRebuild>();

  public ScriniumDbContext(DbContextOptions<ScriniumDbContext> options) : base(options)
  {
  }

  /// <summary>The PostgreSQL sequence document numbers come from (see <see cref="Bundle.DocumentNumber"/>).</summary>
  public const string DocumentNumberSequence = "DocumentNumbers";

  // Same SQL on PostgreSQL and SQLite.
  private const string PendingDeliveryFilter = """
    "ProcessedAt" IS NULL
    """;

  // Same SQL on PostgreSQL and SQLite. The stage names are IngestionStage.Done and IngestionStage.Failed.
  private const string UnfinishedJobFilter = """
    "Stage" NOT IN ('Done', 'Failed')
    """;

  // Same SQL on PostgreSQL and SQLite.
  private const string PendingRenditionFilter = """
    "FailedAt" IS NULL
    """;

  // Same SQL on PostgreSQL and SQLite. Only conversions point at an original.
  private const string DirectAclFilter = """
    "SourceRuleId" IS NULL
    """;

  private const string TagAclFilter = """
    "SourceRuleId" IS NOT NULL
    """;

  private const string ConversionFilter = """
    "ConvertedFromId" IS NOT NULL
    """;

  /// <summary>The stored length of status and stage names.</summary>
  private const int StateNameLength = 20;

  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    // SQLite (the tests) has no sequences; numbers come through IDocumentNumberAllocator there.
    if (Database.IsNpgsql())
    {
      modelBuilder.HasSequence<long>(DocumentNumberSequence);
    }

    modelBuilder.Entity<SourceFile>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.ConvertedFromId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new Identity(value.Value));
      entity.Property(e => e.BlobKey).IsRequired().HasMaxLength(255);
      entity.Property(e => e.FileName).IsRequired().HasMaxLength(SourceFile.MaxFileNameLength);
      entity.Property(e => e.ContentType).IsRequired().HasMaxLength(255);
      entity.Property(e => e.ContentHash).IsRequired().HasMaxLength(SourceFile.ContentHashLength);
      entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(StateNameLength);

      // A conversion points at its original; an original cannot be deleted while a conversion exists.
      entity.HasOne<SourceFile>().WithMany().HasForeignKey(e => e.ConvertedFromId).OnDelete(DeleteBehavior.Restrict);

      // An original has at most one conversion (CONV-1): a second Convert commit fails instead of adding another.
      entity.HasIndex(e => e.ConvertedFromId).IsUnique().HasFilter(ConversionFilter);
      entity.HasIndex(e => e.ContentHash);
    });

    modelBuilder.Entity<PageText>(entity =>
    {
      // Keyed by the page, like renditions: a sheet finds its text through SourceFileId and SourceIndex.
      entity.HasKey(e => new { e.SourceFileId, e.SourceIndex });
      entity.Property(e => e.SourceFileId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Text).IsRequired();
      entity.Property(e => e.Source).HasConversion<string>().HasMaxLength(StateNameLength);
      entity.HasOne<SourceFile>().WithMany().HasForeignKey(e => e.SourceFileId).OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<PageBarcode>(entity =>
    {
      // Keyed by the page, like its text; a page can have several, also the same value twice (ING-8).
      entity.HasKey(e => new { e.SourceFileId, e.SourceIndex, e.Ordinal });
      entity.Property(e => e.SourceFileId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Type).HasConversion<string>().HasMaxLength(StateNameLength);
      entity.Property(e => e.Value).IsRequired().HasMaxLength(PageBarcode.MaxValueLength);
      entity.Ignore(e => e.Corners);
      entity.HasOne<SourceFile>().WithMany().HasForeignKey(e => e.SourceFileId).OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<SourceFileMetadata>(entity =>
    {
      // Key/value rows; a key may repeat, so the position is part of the key.
      entity.HasKey(e => new { e.SourceFileId, e.Ordinal });
      entity.Property(e => e.SourceFileId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Key).IsRequired().HasMaxLength(MetadataKey.MaxLength);
      entity.Property(e => e.Value).IsRequired().HasMaxLength(FileMetadataPolicy.MaxValueLength);
      entity.HasOne<SourceFile>().WithMany().HasForeignKey(e => e.SourceFileId).OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<Bundle>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.CreatedBy).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.DocumentTypeId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new Identity(value.Value));
      entity.Property(e => e.Title).HasMaxLength(TitleRules.MaxLength);
      entity.Property(e => e.PropertiesChangedBy).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new Identity(value.Value));

      // A second safety net behind the service's version check and row lock: a stale save fails instead of overwriting.
      entity.Property(e => e.PropertiesVersion).IsConcurrencyToken().HasDefaultValue(1L);

      // Tags are loaded from the BundleTags table by the repository, not stored on the row.
      entity.Ignore(e => e.TagIds);

      // A document type can't be deleted while a bundle has it (archive it instead).
      entity.HasOne<DocumentType>().WithMany().HasForeignKey(e => e.DocumentTypeId).OnDelete(DeleteBehavior.Restrict);
      entity.HasIndex(e => e.DocumentTypeId);

      // Nor can a status, or someone the bundle is assigned to (WORK-1).
      entity.Property(e => e.StatusId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new Identity(value.Value));
      entity.Property(e => e.AssignedToId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new Identity(value.Value));
      entity.HasOne<Status>().WithMany().HasForeignKey(e => e.StatusId).OnDelete(DeleteBehavior.Restrict);
      entity.HasOne<Principal>().WithMany().HasForeignKey(e => e.AssignedToId).OnDelete(DeleteBehavior.Restrict);
      entity.HasIndex(e => e.StatusId);
      entity.HasIndex(e => e.AssignedToId);

      // Entries and their tokens are loaded from the Acls table by the repository, not stored on the row.
      entity.Ignore(e => e.AllowedAccessTokens);
      entity.Ignore(e => e.AccessEntries);

      // A document number belongs to one bundle only, and is never reused.
      entity.HasIndex(e => e.DocumentNumber).IsUnique();
    });

    modelBuilder.Entity<Sheet>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.BundleId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.SourceFileId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.UploadedBy).HasConversion(id => id.Value, value => new Identity(value));

      // The page's text, its source and the page's barcodes are loaded from their own tables by the repository.
      entity.Ignore(e => e.PageText);
      entity.Ignore(e => e.PageTextSource);
      entity.Ignore(e => e.Barcodes);

      // A bundle cannot be deleted while it has sheets.
      entity.HasOne<Bundle>().WithMany().HasForeignKey(e => e.BundleId).OnDelete(DeleteBehavior.Restrict);

      // A source file cannot be deleted while any sheet shows one of its pages.
      entity.HasOne<SourceFile>().WithMany().HasForeignKey(e => e.SourceFileId).OnDelete(DeleteBehavior.Restrict);

      // No two sheets of one bundle share a position; also the index for ordering a bundle's sheets.
      entity.HasIndex(e => new { e.BundleId, e.Position }).IsUnique();
      entity.HasIndex(e => e.SourceFileId);
    });

    modelBuilder.Entity<Tag>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.CreatedBy).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Name).IsRequired().HasMaxLength(TagRules.MaxNameLength);
      entity.Property(e => e.NameKey).IsRequired().HasMaxLength(TagRules.MaxNameLength);
      entity.Property(e => e.Color).HasConversion(c => TagRules.ColorName(c), value => Enum.Parse<TagColor>(value, true)).HasMaxLength(StateNameLength);
      entity.Property(e => e.Description).HasMaxLength(TagRules.MaxDescriptionLength);
      entity.Property(e => e.Kind).HasConversion<int>();
      entity.Ignore(e => e.IsArchived);
      entity.Ignore(e => e.IsAccess);

      // Names are unique ignoring case across both kinds, archived tags included.
      entity.HasIndex(e => e.NameKey).IsUnique();
    });

    modelBuilder.Entity<AccessTagGrant>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.TagId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.GroupToken).IsRequired().HasMaxLength(255);
      entity.Property(e => e.Level).HasConversion<int>();
      entity.Property(e => e.CreatedBy).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.ChangedBy).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new Identity(value.Value));

      // One grant per tag and group; grants go with their tag.
      entity.HasIndex(e => new { e.TagId, e.GroupToken }).IsUnique();
      entity.HasOne<Tag>().WithMany().HasForeignKey(e => e.TagId).OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<AccessTagDelegationEntry>(entity =>
    {
      entity.HasKey(e => new { e.TagId, e.GroupToken, e.Right });
      entity.Property(e => e.TagId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.GroupToken).IsRequired().HasMaxLength(255);
      entity.Property(e => e.Right).HasConversion<int>();

      // "Which tags may my groups remove" ("Routed to me", slice 3).
      entity.HasIndex(e => new { e.GroupToken, e.Right });
      entity.HasOne<Tag>().WithMany().HasForeignKey(e => e.TagId).OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<DocumentType>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.CreatedBy).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Name).IsRequired().HasMaxLength(DocumentTypeRules.MaxNameLength);
      entity.Property(e => e.NameKey).IsRequired().HasMaxLength(DocumentTypeRules.MaxNameLength);
      entity.Property(e => e.Description).HasMaxLength(DocumentTypeRules.MaxDescriptionLength);
      entity.Ignore(e => e.IsArchived);

      // The statuses are loaded from DocumentTypeStatuses by the repository, not stored on the row.
      entity.Ignore(e => e.StatusIds);

      // Names are unique ignoring case, archived types included.
      entity.HasIndex(e => e.NameKey).IsUnique();
    });

    modelBuilder.Entity<Status>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.CreatedBy).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Name).IsRequired().HasMaxLength(StatusRules.MaxNameLength);
      entity.Property(e => e.NameKey).IsRequired().HasMaxLength(StatusRules.MaxNameLength);
      entity.Property(e => e.Description).HasMaxLength(StatusRules.MaxDescriptionLength);
      entity.Property(e => e.Category).HasConversion<string>().HasMaxLength(StateNameLength);
      entity.Ignore(e => e.IsArchived);

      // Names are unique ignoring case, archived statuses included.
      entity.HasIndex(e => e.NameKey).IsUnique();
    });

    modelBuilder.Entity<DocumentTypeStatus>(entity =>
    {
      entity.HasKey(e => new { e.DocumentTypeId, e.StatusId });
      entity.Property(e => e.DocumentTypeId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.StatusId).HasConversion(id => id.Value, value => new Identity(value));

      // A type's list goes with it; a status can't be deleted while a type lists it.
      entity.HasOne<DocumentType>().WithMany().HasForeignKey(e => e.DocumentTypeId).OnDelete(DeleteBehavior.Cascade);
      entity.HasOne<Status>().WithMany().HasForeignKey(e => e.StatusId).OnDelete(DeleteBehavior.Restrict);
      entity.HasIndex(e => e.StatusId);
    });

    modelBuilder.Entity<BundleTag>(entity =>
    {
      entity.HasKey(e => new { e.BundleId, e.TagId });
      entity.Property(e => e.BundleId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.TagId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.AddedBy).HasConversion(id => id.Value, value => new Identity(value));

      // A bundle's tags go with it; a tag can't be deleted while a bundle carries it (archive it instead).
      entity.HasOne<Bundle>().WithMany().HasForeignKey(e => e.BundleId).OnDelete(DeleteBehavior.Cascade);
      entity.HasOne<Tag>().WithMany().HasForeignKey(e => e.TagId).OnDelete(DeleteBehavior.Restrict);

      // Use counts and "documents with this tag".
      entity.HasIndex(e => e.TagId);
    });

    modelBuilder.Entity<Principal>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(StateNameLength);
      entity.Property(e => e.Issuer).HasMaxLength(Principal.MaxIssuerLength);
      entity.Property(e => e.ExternalId).IsRequired().HasMaxLength(Principal.MaxExternalIdLength);
      entity.Property(e => e.DisplayName).IsRequired().HasMaxLength(Principal.MaxDisplayNameLength);
      entity.Property(e => e.Email).HasMaxLength(Principal.MaxEmailLength);

      // One principal per provider identity; roles and Scrinium's own services have no issuer, and two
      // nulls count as equal here, so a role key is unique too.
      entity.HasIndex(e => new { e.Kind, e.Issuer, e.ExternalId }).IsUnique().AreNullsDistinct(false);
    });

    modelBuilder.Entity<Membership>(entity =>
    {
      entity.HasKey(e => new { e.PrincipalId, e.GroupId });
      entity.Property(e => e.PrincipalId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.GroupId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Source).HasConversion<string>().HasMaxLength(StateNameLength);

      // Memberships go with either side.
      entity.HasOne<Principal>().WithMany().HasForeignKey(e => e.PrincipalId).OnDelete(DeleteBehavior.Cascade);
      entity.HasOne<Principal>().WithMany().HasForeignKey(e => e.GroupId).OnDelete(DeleteBehavior.Cascade);
      entity.HasIndex(e => e.GroupId);
    });

    modelBuilder.Entity<RoleMapping>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.RoleId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.PrincipalId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.CreatedBy).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new Identity(value.Value));
      entity.Property(e => e.Source).HasConversion<string>().HasMaxLength(StateNameLength);

      // A mapping goes with its role or its target; one row per role and target.
      entity.HasOne<Principal>().WithMany().HasForeignKey(e => e.RoleId).OnDelete(DeleteBehavior.Cascade);
      entity.HasOne<Principal>().WithMany().HasForeignKey(e => e.PrincipalId).OnDelete(DeleteBehavior.Cascade);
      entity.HasIndex(e => new { e.RoleId, e.PrincipalId }).IsUnique();
      entity.HasIndex(e => e.PrincipalId);
    });

    modelBuilder.Entity<Acl>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.ResourceId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.PrincipalToken).IsRequired().HasMaxLength(255);
      entity.Property(e => e.Level).HasConversion<int>();
      entity.Property(e => e.Source).HasConversion<int>();
      entity.Property(e => e.SourceRuleId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new Identity(value.Value));
      entity.Property(e => e.SourceTagId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new Identity(value.Value));
      entity.Property(e => e.CreatedBy).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new Identity(value.Value));
      entity.Ignore(e => e.IsDirect);

      // Rows per source (POC-5b): at most one direct row per bundle and token (this index also serves "a bundle's
      // entries"), and at most one row per bundle, token, source and grant.
      entity.HasIndex(e => new { e.ResourceId, e.PrincipalToken }).IsUnique().HasFilter(DirectAclFilter).HasDatabaseName("IX_Acls_Direct");
      entity.HasIndex(e => new { e.ResourceId, e.PrincipalToken, e.Source, e.SourceRuleId }).IsUnique().HasFilter(TagAclFilter).HasDatabaseName("IX_Acls_FromTag");

      // "Which bundles carry this tag's rows" (the re-apply and its pending count).
      entity.HasIndex(e => e.SourceTagId).HasFilter(TagAclFilter);

      // "Does this caller hold Manage anywhere" (the principal picker).
      entity.HasIndex(e => new { e.PrincipalToken, e.Level });

      // ACL rows belong to a bundle and go with it.
      entity.HasOne<Bundle>().WithMany().HasForeignKey(e => e.ResourceId).OnDelete(DeleteBehavior.Cascade);
    });

    modelBuilder.Entity<OutboxMessage>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Type).IsRequired().HasMaxLength(100);
      entity.Property(e => e.Payload).IsRequired();
      entity.Property(e => e.CreatedAt).IsRequired();

      // Who did it and from where (AUDIT-0). No foreign key to Principals: the record outlives the principal.
      entity.Property(e => e.ActorPrincipalId).IsRequired().HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.ActorKind).IsRequired().HasConversion<int>();
      entity.Property(e => e.OccurredAt).IsRequired();
      entity.Property(e => e.ClientId).HasMaxLength(Actor.MaxClientIdLength);
      entity.Property(e => e.IpAddress).HasMaxLength(Actor.MaxIpAddressLength);

      // Deliveries are saved with their event and go with it when it is deleted.
      entity.HasMany(e => e.Deliveries).WithOne().HasForeignKey(d => d.MessageId).OnDelete(DeleteBehavior.Cascade);
      entity.Navigation(e => e.Deliveries).HasField("_deliveries").UsePropertyAccessMode(PropertyAccessMode.Field);
    });

    modelBuilder.Entity<OutboxDelivery>(entity =>
    {
      entity.HasKey(e => new { e.MessageId, e.Consumer });
      entity.Property(e => e.MessageId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Consumer).IsRequired().HasMaxLength(OutboxDelivery.MaxConsumerLength);
      entity.Property(e => e.CreatedAt).IsRequired();
      entity.Property(e => e.LastError).HasMaxLength(OutboxDelivery.MaxErrorLength);
      entity.Property(e => e.LockedBy).HasMaxLength(OutboxDelivery.MaxLockedByLength);

      // The claim scans one consumer's pending deliveries, oldest first.
      entity.HasIndex(e => new { e.Consumer, e.CreatedAt }).HasFilter(PendingDeliveryFilter);
    });

    modelBuilder.Entity<IngestionJob>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.SourceFileId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.BundleId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.UploadedBy).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Stage).HasConversion<string>().HasMaxLength(StateNameLength);
      entity.Property(e => e.FailedStage).HasConversion<string>().HasMaxLength(StateNameLength);
      entity.Property(e => e.LockedBy).HasMaxLength(IngestionJob.MaxLockedByLength);
      entity.Property(e => e.LastError).HasMaxLength(IngestionJob.MaxErrorLength);
      entity.Property(e => e.RejectionReason).HasMaxLength(IngestionJob.MaxRejectionReasonLength);

      // A source file cannot be deleted while a job refers to it. BundleId has no foreign key on purpose:
      // a job outlives a bundle deleted while it waited, and then fails with a clear error.
      entity.HasOne<SourceFile>().WithMany().HasForeignKey(e => e.SourceFileId).OnDelete(DeleteBehavior.Restrict);

      // The claim scans unfinished jobs by when they are due.
      entity.HasIndex(e => e.NotBefore).HasFilter(UnfinishedJobFilter);
      entity.HasIndex(e => e.SourceFileId);
      entity.HasIndex(e => e.BundleId);

      // The upload list (API-2): newest first, and a user's own uploads.
      entity.HasIndex(e => e.CreatedAt);
      entity.HasIndex(e => new { e.UploadedBy, e.CreatedAt });
    });

    modelBuilder.Entity<IngestionJobEvent>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).ValueGeneratedOnAdd();
      entity.Property(e => e.JobId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(StateNameLength);
      entity.Property(e => e.Stage).HasConversion<string>().HasMaxLength(StateNameLength);
      entity.Property(e => e.Detail).HasMaxLength(IngestionJobEvent.MaxDetailLength);

      // A job's timeline goes with it.
      entity.HasOne<IngestionJob>().WithMany().HasForeignKey(e => e.JobId).OnDelete(DeleteBehavior.Cascade);
      entity.HasIndex(e => e.JobId);
    });

    modelBuilder.Entity<RenditionRequest>(entity =>
    {
      // One row per page and kind, like the rendition blob it asks for.
      entity.HasKey(e => new { e.SourceFileId, e.SourceIndex, e.Kind });
      entity.Property(e => e.SourceFileId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Kind).HasConversion<string>().HasMaxLength(StateNameLength);
      entity.Property(e => e.LeaseOwner).HasMaxLength(RenditionRequest.MaxLeaseOwnerLength);
      entity.Property(e => e.LastError).HasMaxLength(RenditionRequest.MaxErrorLength);
      entity.HasOne<SourceFile>().WithMany().HasForeignKey(e => e.SourceFileId).OnDelete(DeleteBehavior.Cascade);

      // The claim scans pending requests by when they are due.
      entity.HasIndex(e => e.NotBefore).HasFilter(PendingRenditionFilter);
    });

    modelBuilder.Entity<ServiceHeartbeat>(entity =>
    {
      // One row per process (ADMIN-1), rewritten every heartbeat interval.
      entity.HasKey(e => e.InstanceId);
      entity.Property(e => e.InstanceId).HasMaxLength(ServiceHeartbeat.MaxInstanceIdLength);
      entity.Property(e => e.Service).HasConversion<string>().HasMaxLength(StateNameLength);
      entity.Property(e => e.Host).IsRequired().HasMaxLength(ServiceHeartbeat.MaxHostLength);
      entity.Property(e => e.Version).IsRequired().HasMaxLength(ServiceHeartbeat.MaxVersionLength);
      entity.Property(e => e.MigrationId).HasMaxLength(ServiceHeartbeat.MaxMigrationIdLength);
      entity.Property(e => e.Checks).IsRequired();
      entity.Property(e => e.CurrentWork).HasMaxLength(ServiceHeartbeat.MaxCurrentWorkLength);
    });

    modelBuilder.Entity<SearchIndexRebuild>(entity =>
    {
      // ADMIN-1. At most one active row: on PostgreSQL a partial unique index over the active states, made in
      // the migration (EF can't model an index over a constant).
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.RequestedBy).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.LastKey).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new Identity(value.Value));
      entity.Property(e => e.State).HasConversion<string>().HasMaxLength(StateNameLength);
      entity.Property(e => e.TargetIndex).HasMaxLength(SearchIndexRebuild.MaxIndexNameLength);
      entity.Property(e => e.RefreshInterval).IsRequired().HasMaxLength(SearchIndexRebuild.MaxRefreshIntervalLength);
      entity.Property(e => e.LastError).HasMaxLength(SearchIndexRebuild.MaxErrorLength);
      entity.Property(e => e.LockedBy).HasMaxLength(SearchIndexRebuild.MaxLockedByLength);
      entity.Ignore(e => e.IsActive);
      entity.Ignore(e => e.WritesToTarget);
      entity.HasIndex(e => e.RequestedAt);
    });
  }
}