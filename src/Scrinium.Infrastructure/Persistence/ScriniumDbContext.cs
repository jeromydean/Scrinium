using Microsoft.EntityFrameworkCore;
using Scrinium.Core.Models;
using Scrinium.Core.ValueObjects;

namespace Scrinium.Infrastructure.Persistence;

public class ScriniumDbContext : DbContext
{
  public DbSet<Bundle> Bundles => Set<Bundle>();
  public DbSet<Sheet> Sheets => Set<Sheet>();
  public DbSet<Tag> Tags => Set<Tag>();

  public ScriniumDbContext(DbContextOptions<ScriniumDbContext> options) : base(options)
  {
  }

  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    modelBuilder.Entity<Bundle>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.Name).IsRequired().HasMaxLength(255);
    });

    modelBuilder.Entity<Sheet>(entity =>
    {
      entity.HasKey(e => e.Id);
      entity.Property(e => e.Id).HasConversion(id => id.Value, value => new Identity(value));
      entity.Property(e => e.BundleId).HasConversion(id => id.Value, value => new Identity(value));
      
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
  }
}
