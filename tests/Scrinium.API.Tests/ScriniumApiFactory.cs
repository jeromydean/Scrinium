using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Scrinium.Core.Interfaces;
using Scrinium.Infrastructure.Persistence;

namespace Scrinium.API.Tests;

/// <summary>
/// Hosts the real API in memory with SQLite instead of PostgreSQL (document numbers from a counter
/// instead of the sequence), a mocked blob store and search, and a
/// static OIDC configuration holding a test signing key, so no request leaves the process.
/// </summary>
public sealed class ScriniumApiFactory : WebApplicationFactory<Program>
{
  private readonly SqliteConnection _connection;
  private int _blobCounter;

  public ScriniumApiFactory()
  {
    _connection = new SqliteConnection("Filename=:memory:");
    _connection.Open();

    using (ScriniumDbContext db = CreateDbContext())
    {
      db.Database.EnsureCreated();
    }

    Storage
      .Setup(s => s.UploadBlobAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => $"blob-{Interlocked.Increment(ref _blobCounter)}");
  }

  /// <summary>The key the API trusts; sign tokens with it to be accepted.</summary>
  public RsaSecurityKey SigningKey { get; } = TestTokens.CreateSigningKey();

  public Mock<IStorageService> Storage { get; } = new();

  /// <summary>Hands out document numbers to the API and to tests that seed bundles directly.</summary>
  public CountingDocumentNumberAllocator DocumentNumbers { get; } = new();

  /// <summary>Replaces the search index (OpenSearch). Call <c>Reset()</c> before each test that sets it up or verifies it.</summary>
  public Mock<ISearchService> Search { get; } = new();

  /// <summary>A context on the API's database, for assertions. Dispose it.</summary>
  public ScriniumDbContext CreateDbContext()
  {
    return new ScriniumDbContext(new DbContextOptionsBuilder<ScriniumDbContext>().UseSqlite(_connection).Options);
  }

  protected override void ConfigureWebHost(IWebHostBuilder builder)
  {
    builder.UseEnvironment(Environments.Development);
    builder.UseSetting("ConnectionStrings:DefaultConnection", "Host=unused-in-tests");
    builder.UseSetting("Authentication:Jwt:Authority", TestTokens.Issuer);
    builder.UseSetting("Authentication:Jwt:Audience", TestTokens.Audience);

    builder.ConfigureTestServices(services =>
    {
      services.RemoveAll<DbContextOptions<ScriniumDbContext>>();
      services.RemoveAll<IDbContextOptionsConfiguration<ScriniumDbContext>>();
      services.AddDbContext<ScriniumDbContext>(options => options.UseSqlite(_connection));

      services.RemoveAll<IDocumentNumberAllocator>();
      services.AddSingleton<IDocumentNumberAllocator>(DocumentNumbers);

      services.RemoveAll<IStorageService>();
      services.AddSingleton(Storage.Object);

      services.RemoveAll<ISearchService>();
      services.AddSingleton(Search.Object);

      // A static configuration replaces Keycloak's discovery document: the issuer and signing
      // keys come from here, so the handler never fetches metadata over the network.
      services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, bearer =>
      {
        OpenIdConnectConfiguration configuration = new() { Issuer = TestTokens.Issuer };
        configuration.SigningKeys.Add(SigningKey);
        bearer.Configuration = configuration;
      });
    });
  }

  protected override void Dispose(bool disposing)
  {
    base.Dispose(disposing);
    if (disposing)
    {
      _connection.Dispose();
    }
  }
}