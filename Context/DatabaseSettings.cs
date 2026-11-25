using System.Globalization;
using Npgsql;

namespace StayBook.Context;

/// <summary>
/// Database configuration resolved from <c>Database:*</c>, <c>ConnectionStrings:Sqlite</c>,
/// <c>ConnectionStrings:Postgres</c> and the <c>SUPABASE_DB_*</c> variables.
/// </summary>
public sealed record DatabaseSettings(
    DatabaseProvider Provider,
    string SqliteConnectionString,
    string PostgresConnectionString,
    bool AutoMigrate,
    bool Seed)
{
    public const string DefaultSqliteConnectionString = "Data Source=storage/database/staybook.db";

    /// <summary>The connection string of the configured provider.</summary>
    public string ConnectionString() => ConnectionString(Provider);

    public string ConnectionString(DatabaseProvider provider) =>
        provider == DatabaseProvider.Sqlite ? SqliteConnectionString : PostgresConnectionString;

    public static DatabaseSettings FromConfiguration(IConfiguration configuration) => new(
        ParseProvider(configuration["Database:Provider"]),
        configuration.GetConnectionString("Sqlite") is { Length: > 0 } sqlite ? sqlite : DefaultSqliteConnectionString,
        configuration.GetConnectionString("Postgres") is { Length: > 0 } postgres ? NormalizePostgres(postgres) : BuildPostgres(configuration),
        configuration.GetValue("Database:AutoMigrate", true),
        configuration.GetValue("Database:Seed", false));

    /// <summary>Accepts <c>sqlite</c> and <c>postgres</c>/<c>postgresql</c>/<c>pgsql</c>/<c>supabase</c>, in any case.</summary>
    public static DatabaseProvider ParseProvider(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        null or "" or "sqlite" => DatabaseProvider.Sqlite,
        "postgres" or "postgresql" or "pgsql" or "supabase" => DatabaseProvider.Postgres,
        _ => throw new InvalidOperationException($"Database provider '{value}' is not supported. Use Sqlite or Postgres."),
    };

    /// <summary>
    /// Turns a <c>postgresql://user:password@host:port/database</c> URI (as Supabase shows it) into an Npgsql
    /// connection string; keyword strings (<c>Host=…;Username=…</c>) pass through. SSL is required unless stated.
    /// </summary>
    public static string NormalizePostgres(string value)
    {
        var text = value.Trim();
        NpgsqlConnectionStringBuilder builder;
        if (text.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            builder = FromUri(text);
        }
        else
        {
            builder = new NpgsqlConnectionStringBuilder(text);
            if (!text.Contains("ssl mode", StringComparison.OrdinalIgnoreCase) && !text.Contains("sslmode", StringComparison.OrdinalIgnoreCase))
            {
                builder.SslMode = SslMode.Require;
            }
        }

        return Finish(builder, builder.Port == 6543);
    }

    private static NpgsqlConnectionStringBuilder FromUri(string uri)
    {
        var rest = uri[(uri.IndexOf("://", StringComparison.Ordinal) + 3)..];
        var query = string.Empty;
        var q = rest.IndexOf('?', StringComparison.Ordinal);
        if (q >= 0)
        {
            query = rest[(q + 1)..];
            rest = rest[..q];
        }

        // The password may itself contain '@', so the host starts after the last one.
        var at = rest.LastIndexOf('@');
        var credentials = at >= 0 ? rest[..at] : string.Empty;
        var location = at >= 0 ? rest[(at + 1)..] : rest;
        var colon = credentials.IndexOf(':', StringComparison.Ordinal);
        var slash = location.IndexOf('/', StringComparison.Ordinal);
        var hostPort = slash >= 0 ? location[..slash] : location;
        var database = slash >= 0 ? location[(slash + 1)..] : string.Empty;
        var portSeparator = hostPort.LastIndexOf(':');

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = portSeparator >= 0 ? hostPort[..portSeparator] : hostPort,
            Port = portSeparator >= 0 ? int.Parse(hostPort[(portSeparator + 1)..], CultureInfo.InvariantCulture) : 5432,
            Database = database.Length > 0 ? Uri.UnescapeDataString(database) : "postgres",
            Username = Uri.UnescapeDataString(colon >= 0 ? credentials[..colon] : credentials),
            Password = colon >= 0 ? Uri.UnescapeDataString(credentials[(colon + 1)..]) : null,
            SslMode = SslMode.Require,
        };

        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length == 2 && parts[0].Equals("sslmode", StringComparison.OrdinalIgnoreCase))
            {
                builder.SslMode = Enum.Parse<SslMode>(parts[1].Replace("-", string.Empty, StringComparison.Ordinal), ignoreCase: true);
            }
        }

        return builder;
    }

    private static string BuildPostgres(IConfiguration configuration)
    {
        var port = int.Parse(configuration["SUPABASE_DB_PORT"] is { Length: > 0 } p ? p : "5432", CultureInfo.InvariantCulture);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = configuration["SUPABASE_DB_HOST"] is { Length: > 0 } host ? host : "localhost",
            Port = port,
            Database = configuration["SUPABASE_DB_NAME"] is { Length: > 0 } name ? name : "postgres",
            Username = configuration["SUPABASE_DB_USER"] is { Length: > 0 } user ? user : "postgres",
            Password = configuration["SUPABASE_DB_PASSWORD"] ?? string.Empty,
            SslMode = Enum.Parse<SslMode>(configuration["PGSQL_SSLMODE"] is { Length: > 0 } ssl ? ssl : nameof(SslMode.Require), ignoreCase: true),
        };
        return Finish(builder, port == 6543 || configuration.GetValue("SUPABASE_DB_TRANSACTION_POOLER", false));
    }

    private static string Finish(NpgsqlConnectionStringBuilder builder, bool transactionPooler)
    {
        // Supabase does not use Kerberos; skipping GSS also avoids loading libgssapi in the container.
        builder.GssEncryptionMode = GssEncryptionMode.Disable;

        // Supabase's transaction pooler (port 6543) cannot keep prepared statements between transactions.
        if (transactionPooler)
        {
            builder.MaxAutoPrepare = 0;
            builder.NoResetOnClose = true;
        }

        return builder.ConnectionString;
    }
}
