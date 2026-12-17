using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Scrinium.Infrastructure.Persistence;

/// <summary>
/// Builds a <see cref="ScriniumDbContext"/> for the EF Core tools (<c>dotnet ef</c>) without starting the API.
/// It sets no connection string: <c>migrations add</c> needs none, and <c>database update</c> takes one
/// through <c>--connection</c>, so no credentials live in the repository.
/// </summary>
public sealed class ScriniumDbContextFactory : IDesignTimeDbContextFactory<ScriniumDbContext>
{
  /// <inheritdoc />
  public ScriniumDbContext CreateDbContext(string[] args)
  {
    DbContextOptions<ScriniumDbContext> options = new DbContextOptionsBuilder<ScriniumDbContext>()
      .UseNpgsql()
      .Options;

    return new ScriniumDbContext(options);
  }
}