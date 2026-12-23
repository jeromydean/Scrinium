using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Scrinium.Core.Health;
using Scrinium.Infrastructure.Health;

namespace Scrinium.Infrastructure.Tests;

// ADMIN-1: each check is registered under its name with Health:CheckTimeout, and the readiness tag where asked.
public sealed class ScriniumHealthChecksTests
{
  [Fact]
  public void AddScriniumHealth_Checks_AreRegisteredWithTheirNamesTimeoutAndTags()
  {
    ServiceCollection services = new();
    IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Health:CheckTimeout"] = "00:00:07" }).Build();

    services.AddScriniumHealth(configuration, ServiceKind.Processing, "proc-1")
      .AddPostgres(DependencyCheckNames.ReadyTag)
      .AddTika("http://tika.test/")
      .AddIdentityProvider("keycloak", "http://idp.test/realms/x");

    List<HealthCheckRegistration> registrations = services.BuildServiceProvider().GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.ToList();
    Assert.Equal(["PostgreSQL", "Tika", "Identity provider keycloak"], registrations.Select(r => r.Name));
    Assert.All(registrations, r => Assert.Equal(TimeSpan.FromSeconds(7), r.Timeout));
    Assert.Equal([DependencyCheckNames.ReadyTag], registrations[0].Tags);
    Assert.Empty(registrations[1].Tags);
  }

  [Fact]
  public void AddScriniumHealth_BlankInstanceId_ThrowsArgumentException()
  {
    Assert.Throws<ArgumentException>(() => new ServiceCollection().AddScriniumHealth(new ConfigurationBuilder().Build(), ServiceKind.Api, " "));
  }
}