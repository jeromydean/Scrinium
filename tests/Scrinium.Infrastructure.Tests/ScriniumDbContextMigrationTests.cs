using Microsoft.EntityFrameworkCore;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Tests;

public sealed class ScriniumDbContextMigrationTests
{
  [Fact]
  public void HasPendingModelChanges_CurrentModel_ReturnsFalse()
  {
    using ScriniumDbContext context = new ScriniumDbContextFactory().CreateDbContext([]);

    // If this fails, the model changed without a migration. Add one:
    // dotnet dotnet-ef migrations add <Name> --project src/Scrinium.Infrastructure --startup-project src/Scrinium.API
    Assert.False(context.Database.HasPendingModelChanges());
  }

  [Fact]
  public void GetMigrations_CurrentAssembly_ContainsAtLeastOneMigration()
  {
    using ScriniumDbContext context = new ScriniumDbContextFactory().CreateDbContext([]);

    Assert.NotEmpty(context.Database.GetMigrations());
  }
}