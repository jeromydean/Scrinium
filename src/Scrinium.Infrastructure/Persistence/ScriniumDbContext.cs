using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence;

public class ScriniumDbContext : DbContext
{
  public DbSet<Bundle> Bundles => Set<Bundle>();
  public DbSet<Sheet> Sheets => Set<Sheet>();
  public DbSet<Tag> Tags => Set<Tag>();
  public DbSet<User> Users => Set<User>();
  public DbSet<Acl> Acls => Set<Acl>();
  public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

  public ScriniumDbContext(DbContextOptions<ScriniumDbContext> options) : base(options)
  {
  }

  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    modelBuilder.Entity<Bundle>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Name).IsRequired().HasMaxLength(Bundle.MaxNameLength);

      // Tokens are loaded from the Acls table by the repositories, not stored on the row.
      entity.Ignore(e => e.AllowedAccessTokens);
    });

    modelBuilder.Entity<Sheet>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.BundleId).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.OriginalBundleId).HasConversion(id => id == null ? (Guid?)null : id.Value, value => value == null ? null : new Identity(value.Value));
      entity.Ignore(e => e.AllowedAccessTokens);

      entity.HasOne<Bundle>()
        .WithMany(b => b.Sheets)
        .HasForeignKey(s => s.BundleId);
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
    });

    modelBuilder.Entity<OutboxMessage>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Type).IsRequired().HasMaxLength(100);
      entity.Property(e => e.Payload).IsRequired();
      entity.Property(e => e.CreatedAt).IsRequired();
      entity.Property(e => e.ProcessedAt);
      entity.Property(e => e.LastError).HasMaxLength(OutboxMessage.MaxErrorLength);
      entity.HasIndex(e => new { e.ProcessedAt, e.CreatedAt });
    });
  }
}