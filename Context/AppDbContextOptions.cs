using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using StayBook.Context.Interceptors;

namespace StayBook.Context;

/// <summary>
/// The only place that turns a <see cref="DatabaseProvider"/> into EF Core configuration. SQLite runs on
/// <see cref="AppDbContext"/> (migrations in <c>Data/Migrations</c>), PostgreSQL on <see cref="PostgresAppDbContext"/>
/// (migrations in <c>Data/Migrations/Postgres</c>); services only ever see <see cref="AppDbContext"/>.
/// </summary>
public static class AppDbContextOptions
{
    /// <summary>Configures EF Core; a null <paramref name="clock"/> disables timestamp stamping (used when copying rows verbatim).</summary>
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder builder, DatabaseProvider provider, string connectionString, TimeProvider? clock)
    {
        if (provider == DatabaseProvider.Sqlite)
        {
            EnsureSqliteDirectory(connectionString);
            builder.UseSqlite(connectionString);
            builder.AddInterceptors(new SqlitePragmaInterceptor());
        }
        else
        {
            builder.UseNpgsql(connectionString);
        }

        if (clock is not null)
        {
            builder.AddInterceptors(new TimestampInterceptor(clock));
        }

        return builder;
    }

    /// <summary>SQLite options (tests, the v1 reader and backups).</summary>
    public static DbContextOptions<AppDbContext> Create(string connectionString, TimeProvider? clock)
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>();
        Configure(builder, DatabaseProvider.Sqlite, connectionString, clock);
        return builder.Options;
    }

    /// <summary>A context for <paramref name="provider"/> outside dependency injection (CLI commands, tests).</summary>
    public static AppDbContext CreateContext(DatabaseProvider provider, string connectionString, TimeProvider? clock)
    {
        if (provider == DatabaseProvider.Sqlite)
        {
            return new AppDbContext(Create(connectionString, clock));
        }

        var builder = new DbContextOptionsBuilder<PostgresAppDbContext>();
        Configure(builder, provider, connectionString, clock);
        return new PostgresAppDbContext(builder.Options);
    }

    private static void EnsureSqliteDirectory(string connectionString)
    {
        var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
        if (string.IsNullOrEmpty(dataSource) || dataSource == ":memory:" || dataSource.StartsWith("file:", StringComparison.Ordinal))
        {
            return;
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(dataSource));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }
}
