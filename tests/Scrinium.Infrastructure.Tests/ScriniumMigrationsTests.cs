using Microsoft.EntityFrameworkCore;
using Scrinium.Infrastructure.Health;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.Infrastructure.Tests;

public sealed class ScriniumMigrationsTests
{
  [Fact]
  public void LatestKnown_Always_IsTheLastMigrationEfKnows()
  {
    using (ScriniumDbContext db = new ScriniumDbContextFactory().CreateDbContext([]))
    {
      Assert.Equal(db.Database.GetMigrations().Last(), ScriniumMigrations.LatestKnown);
    }
  }
}