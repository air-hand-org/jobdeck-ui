using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ui.Bff.DB;
using ui.Bff.Session;

namespace UI.Tests.Bff;

public sealed class PostgresUISessionStoreTests
{
    [Fact]
    public async Task SavesSessionAndProfileInMigratedDatabase()
    {
        var connectionString = Environment.GetEnvironmentVariable("UI_TEST_POSTGRES");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(connectionString), "Requires a disposable PostgreSQL database (UI_TEST_POSTGRES).");
        var cancellationToken = TestContext.Current.CancellationToken;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["ConnectionStrings:Postgres"] = connectionString }).Build();

        var migrationOptions = new DbContextOptionsBuilder<ApplicationDbContext>();
        migrationOptions.UseNpgsql(connectionString, options => options.MigrationsHistoryTable("__EFMigrationsHistory", "public"));
        migrationOptions.UseOpenIddict();
        await using (var migrationContext = new ApplicationDbContext(migrationOptions.Options))
        {
            await migrationContext.Database.MigrateAsync(cancellationToken);
        }

        var services = new ServiceCollection();
        services.AddPooledDbContextFactory<ApplicationDbContext>(options => PostgresConfiguration.ConfigureRuntime(options, configuration));
        await using var provider = services.BuildServiceProvider();
        var store = new PostgresUISessionStore(
            provider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>(),
            TimeProvider.System,
            new EphemeralDataProtectionProvider());
        var session = new UISession(Guid.NewGuid(), "test-access-token", DateTimeOffset.UtcNow.AddMinutes(10), new UIUserProfile("test profile"));

        await store.SetSessionAsync(session, cancellationToken);
        var saved = await store.GetSessionAsync(session.SessionId, cancellationToken);

        Assert.NotNull(saved);
        Assert.Equal(session.AccessToken, saved.AccessToken);
        Assert.Equal(session.Profile, saved.Profile);
    }
}
