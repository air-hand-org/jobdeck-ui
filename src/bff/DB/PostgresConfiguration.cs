using Npgsql;
using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace ui.Bff.DB;

public sealed class PostgresConfiguration
{
    public static void ConfigureRuntime(DbContextOptionsBuilder options, IConfiguration configuration)
    {
        options.UseNpgsql(GetRuntimeConnectionString(configuration), ConfigureMigrations);
        options.UseOpenIddict();
    }

    internal static string GetRuntimeConnectionString(IConfiguration configuration) =>
        new NpgsqlConnectionStringBuilder(GetConnectionString(configuration))
        {
            SearchPath = "ui",
        }.ConnectionString;

    internal static void ConfigureMigrations(NpgsqlDbContextOptionsBuilder options) =>
        options.MigrationsHistoryTable("__EFMigrationsHistory", "public");

    public static string GetConnectionString(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Postgres");
        if (!string.IsNullOrEmpty(connectionString))
        {
            return connectionString;
        }
        var connectionStringBuilder = new NpgsqlConnectionStringBuilder
        {
            Host = Required(configuration, "POSTGRES_HOST"),
            Port = int.Parse(
                Required(configuration, "POSTGRES_PORT")
            ),
            Database = Required(configuration, "POSTGRES_DB"),
            Username = Required(configuration, "POSTGRES_USER"),
            Password = Required(configuration, "POSTGRES_PASSWORD"),
        };

        return connectionStringBuilder.ConnectionString;
    }

    private static string Required(IConfiguration configuration, string name) => configuration[name] ?? throw new InvalidOperationException($"{name} is required.");
}
