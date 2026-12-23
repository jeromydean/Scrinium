using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Ingestion;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence;

public class ScriniumDbContext : DbContext
{
  public DbSet<Bundle> Bundles => Set<Bundle>();
  public DbSet<Sheet> Sheets => Set<Sheet>();
  public DbSet<SourceFile> SourceFiles => Set<SourceFile>();
  public DbSet<PageText> PageTexts => Set<PageText>();
  public DbSet<SourceFileMetadata> SourceFileMetadata => Set<SourceFileMetadata>();
  public DbSet<Tag> Tags => Set<Tag>();
  public DbSet<User> Users => Set<User>();
  public DbSet<Acl> Acls => Set<Acl>();
  public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
  public DbSet<OutboxDelivery> OutboxDeliveries => Set<OutboxDelivery>();
  public DbSet<IngestionJobEvent> IngestionJobEvents => Set<IngestionJobEvent>();
  public DbSet<IngestionJob> IngestionJobs => Set<IngestionJob>();
  public DbSet<RenditionRequest> RenditionRequests => Set<RenditionRequest>();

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
      entity.Property(e => e.CreatedBy).IsRequired().HasMaxLength(Bundle.MaxCreatedByLength);

      // Tokens are loaded from the Acls table by the repository, not stored on the row.
      entity.Ignore(e => e.AllowedAccessTokens);

      // A document number belongs to one bundle only, and is never reused.
      entity.HasIndex(e => e.DocumentNumber).IsUnique();
    });

    modelBuilder.Entity<Sheet>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.BundleId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.SourceFileId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.UploadedBy).IsRequired().HasMaxLength(Sheet.MaxUploadedByLength);

      // The page's text and its source are loaded from the PageTexts table by the repository.
      entity.Ignore(e => e.PageText);
      entity.Ignore(e => e.PageTextSource);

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
      entity.Property(e => e.Label).IsRequired().HasMaxLength(50);
    });

    modelBuilder.Entity<User>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Username).IsRequired().HasMaxLength(100);
      entity.Property(e => e.Email).HasMaxLength(255);
    });

    modelBuilder.Entity<Acl>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.ResourceId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.PrincipalToken).IsRequired().HasMaxLength(255);
      entity.HasIndex(e => e.ResourceId);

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
      entity.Property(e => e.UploadedBy).IsRequired().HasMaxLength(IngestionJob.MaxUploadedByLength);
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
  }
}