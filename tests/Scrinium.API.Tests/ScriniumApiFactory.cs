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
using Scrinium.API.Authentication;
using Scrinium.Core.Interfaces;
using Scrinium.Core.Models;
using Scrinium.Core.Security;
using Scrinium.Core.ValueObjects;
using Scrinium.Infrastructure.Health;
using Scrinium.Infrastructure.Ids;
using Scrinium.Infrastructure.Persistence;
using Scrinium.Infrastructure.Persistence.Repositories;

namespace Scrinium.API.Tests;

/// <summary>
/// Hosts the real API in memory with SQLite instead of PostgreSQL (document numbers from a counter
/// instead of the sequence), a mocked blob store and search, and a
/// static OIDC configuration holding a test signing key, so no request leaves the process.
/// </summary>
public sealed class ScriniumApiFactory : WebApplicationFactory<Program>
{
  /// <summary>The client id the test provider treats as a machine.</summary>
  public const string ServiceClientId = "scrinium-import-test";

  /// <summary>A second service client with the Import service role but no default group of its own.</summary>
  public const string NoDefaultServiceClientId = "scrinium-import-nodefault";

  private readonly SqliteConnection _connection;
  private int _blobCounter;

  public ScriniumApiFactory()
  {
    _connection = new SqliteConnection("Filename=:memory:");
    _connection.Open();

    using (ScriniumDbContext db = CreateDbContext())
    {
      db.Database.EnsureCreated();

      // The principals the API resolves the test tokens to, created first so tests can seed ACLs and
      // uploaders with their ids; the API finds the same rows by (issuer, subject or group id).
      PrincipalRepository principals = new(db, new UuidV7IdGenerator(TimeProvider.System), TimeProvider.System);
      DevUserId = principals.ResolveUserAsync(TestTokens.Issuer, TestTokens.DevUserSubject, "user", null).GetAwaiter().GetResult().Id;
      OtherUserId = principals.ResolveUserAsync(TestTokens.Issuer, TestTokens.OtherUserSubject, "other", null).GetAwaiter().GetResult().Id;
      StaffGroupId = principals.ResolveGroupAsync(TestTokens.Issuer, TestTokens.StaffGroupId, "staff").GetAwaiter().GetResult().Id;
      ContributorsGroupId = principals.ResolveGroupAsync(TestTokens.Issuer, TestTokens.ContributorsGroupId, "contributors").GetAwaiter().GetResult().Id;
    }

    Storage
      .Setup(s => s.UploadBlobAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
      .ReturnsAsync(() => $"blob-{Interlocked.Increment(ref _blobCounter)}");
  }

  /// <summary>The principal of <see cref="TestTokens.DevUserSubject"/>.</summary>
  public Identity DevUserId { get; }

  /// <summary>The principal of <see cref="TestTokens.OtherUserSubject"/>.</summary>
  public Identity OtherUserId { get; }

  /// <summary>The principal of the group <see cref="TestTokens.StaffGroupId"/>.</summary>
  public Identity StaffGroupId { get; }

  /// <summary>The principal of the group <see cref="TestTokens.ContributorsGroupId"/>, mapped to Contributor.</summary>
  public Identity ContributorsGroupId { get; }

  /// <summary>The dev user's own token.</summary>
  public string DevUserToken => PrincipalTokens.ForUser(DevUserId);

  /// <summary>The other user's own token.</summary>
  public string OtherUserToken => PrincipalTokens.ForUser(OtherUserId);

  /// <summary>The staff group's token.</summary>
  public string StaffToken => PrincipalTokens.ForGroup(StaffGroupId);

  /// <summary>The contributors group's token.</summary>
  public string ContributorsToken => PrincipalTokens.ForGroup(ContributorsGroupId);

  /// <summary>The tokens a dev user's upload grants: their own and the default group's (staff).</summary>
  public IReadOnlyList<string> DevUserUploadTokens => [DevUserToken, StaffToken];

  /// <summary>
  /// The tokens the API gives the dev user: their own, each group's and each role's (User and Contributor).
  /// The role principals exist once the host has started.
  /// </summary>
  public IReadOnlyList<string> DevUserCallerTokens() => [DevUserToken, StaffToken, ContributorsToken, RoleToken("user"), RoleToken("contributor")];

  /// <summary>The token of the role principal with this key, which the host creates at startup.</summary>
  public string RoleToken(string roleKey)
  {
    using (ScriniumDbContext db = CreateDbContext())
    {
      Principal role = db.Principals.AsNoTracking().Single(p => p.Kind == PrincipalKind.Role && p.ExternalId == roleKey);
      return PrincipalTokens.ForRole(role.Id);
    }
  }

  /// <summary>The key the API trusts; sign tokens with it to be accepted.</summary>
  public RsaSecurityKey SigningKey { get; } = TestTokens.CreateSigningKey();

  /// <summary>A second key the provider trusts, for ES256 tokens.</summary>
  public ECDsaSecurityKey EcSigningKey { get; } = TestTokens.CreateEcSigningKey();

  public Mock<IStorageService> Storage { get; } = new();

  /// <summary>Hands out document numbers to the API and to tests that seed bundles directly.</summary>
  public CountingDocumentNumberAllocator DocumentNumbers { get; } = new();

  /// <summary>Replaces the search index (OpenSearch). Call <c>Reset()</c> before each test that sets it up or verifies it.</summary>
  public Mock<ISearchService> Search { get; } = new();

  /// <summary>Replaces OpenSearch's index admin calls (ADMIN-1); unset calls return defaults.</summary>
  public Mock<ISearchIndexAdmin> SearchAdmin { get; } = new();

  /// <summary>Replaces OpenSearch's index and cluster reads (ADMIN-1); unset calls return defaults.</summary>
  public Mock<ISearchClusterReader> SearchCluster { get; } = new();

  /// <summary>A context on the API's database, for assertions. Dispose it.</summary>
  public ScriniumDbContext CreateDbContext()
  {
    return new ScriniumDbContext(new DbContextOptionsBuilder<ScriniumDbContext>().UseSqlite(_connection).Options);
  }

  protected override void ConfigureWebHost(IWebHostBuilder builder)
  {
    builder.UseEnvironment(Environments.Development);
    builder.UseSetting("ConnectionStrings:DefaultConnection", "Host=unused-in-tests");
    builder.UseSetting("Authentication:Providers:0:Name", TestTokens.ProviderName);
    builder.UseSetting("Authentication:Providers:0:Issuer", TestTokens.Issuer);
    builder.UseSetting("Authentication:Providers:0:Audience", TestTokens.Audience);
    builder.UseSetting("Authentication:Providers:0:DisplayNameClaim", "preferred_username");
    builder.UseSetting("Authentication:Providers:0:MembershipSource", "Claims");
    builder.UseSetting("Authentication:Providers:0:ServiceClients:0", ServiceClientId);
    builder.UseSetting("Authentication:Providers:0:ServiceClients:1", NoDefaultServiceClientId);

    // The test configuration's roles and defaults replace appsettings.Development.json's entry by entry.
    builder.UseSetting("Authentication:RoleMappings:0:Provider", TestTokens.ProviderName);
    builder.UseSetting("Authentication:RoleMappings:0:GroupId", TestTokens.ContributorsGroupId);
    builder.UseSetting("Authentication:RoleMappings:0:Roles:0", "contributor");
    builder.UseSetting("Authentication:RoleMappings:1:Provider", TestTokens.ProviderName);
    builder.UseSetting("Authentication:RoleMappings:1:GroupId", TestTokens.AdminsGroupId);
    builder.UseSetting("Authentication:RoleMappings:1:Roles:0", "system-admin");
    builder.UseSetting("Authentication:RoleMappings:1:Roles:1", "access-admin");
    builder.UseSetting("Authentication:RoleMappings:1:Roles:2", "contributor");
    builder.UseSetting("Authentication:RoleMappings:1:Roles:3", "records-manager");
    builder.UseSetting("Authentication:RoleMappings:2:Provider", TestTokens.ProviderName);
    builder.UseSetting("Authentication:RoleMappings:2:ClientId", ServiceClientId);
    builder.UseSetting("Authentication:RoleMappings:2:Roles:0", "import-service");
    builder.UseSetting("Authentication:RoleMappings:3:Provider", TestTokens.ProviderName);
    builder.UseSetting("Authentication:RoleMappings:3:ClientId", NoDefaultServiceClientId);
    builder.UseSetting("Authentication:RoleMappings:3:Roles:0", "import-service");
    builder.UseSetting("Authentication:ServiceDefaults:0:Provider", TestTokens.ProviderName);
    builder.UseSetting("Authentication:ServiceDefaults:0:ClientId", ServiceClientId);
    builder.UseSetting("Authentication:ServiceDefaults:0:GroupId", TestTokens.ImportsGroupId);
    builder.UseSetting("Access:DefaultGroup:Provider", TestTokens.ProviderName);
    builder.UseSetting("Access:DefaultGroup:GroupId", TestTokens.StaffGroupId);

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

      services.RemoveAll<ISearchIndexAdmin>();
      services.AddSingleton(SearchAdmin.Object);
      services.RemoveAll<ISearchClusterReader>();
      services.AddSingleton(SearchCluster.Object);

      // The health checks answer healthy without calling PostgreSQL, OpenSearch, SeaweedFS or the identity provider.
      FixedDependencyCheck.Replace(services);

      // No heartbeat: it would write to the shared SQLite connection while a test uses it. Tests seed heartbeat rows.
      foreach (ServiceDescriptor heartbeat in services.Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(HeartbeatService)).ToList())
      {
        services.Remove(heartbeat);
      }


      // A static configuration replaces Keycloak's discovery document: the issuer and signing
      // keys come from here, so the handler never fetches metadata over the network.
      services.Configure<JwtBearerOptions>(ProviderSchemes.For(TestTokens.ProviderName), bearer =>
      {
        OpenIdConnectConfiguration configuration = new() { Issuer = TestTokens.Issuer };
        configuration.SigningKeys.Add(SigningKey);
        configuration.SigningKeys.Add(EcSigningKey);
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