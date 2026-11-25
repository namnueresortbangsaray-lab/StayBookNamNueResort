using Microsoft.Extensions.Configuration;
using Npgsql;
using StayBook.Context;

namespace StayBook.Tests.Unit;

public sealed class DatabaseSettingsTests
{
    [Theory]
    [InlineData(null, DatabaseProvider.Sqlite)]
    [InlineData("Sqlite", DatabaseProvider.Sqlite)]
    [InlineData("postgres", DatabaseProvider.Postgres)]
    [InlineData("Supabase", DatabaseProvider.Postgres)]
    [InlineData("pgsql", DatabaseProvider.Postgres)]
    public void ParsesProvider(string? value, DatabaseProvider expected) =>
        Assert.Equal(expected, DatabaseSettings.ParseProvider(value));

    [Fact]
    public void RejectsUnknownProvider() =>
        Assert.Throws<InvalidOperationException>(() => DatabaseSettings.ParseProvider("mysql"));

    [Fact]
    public void ReadsSupabaseUriWithSpecialCharactersInThePassword()
    {
        var builder = new NpgsqlConnectionStringBuilder(DatabaseSettings.NormalizePostgres(
            "postgresql://postgres.abcdefghijkl:p%40ss@word:x@aws-0-ap-southeast-1.pooler.supabase.com:5432/postgres"));

        Assert.Equal("aws-0-ap-southeast-1.pooler.supabase.com", builder.Host);
        Assert.Equal(5432, builder.Port);
        Assert.Equal("postgres", builder.Database);
        Assert.Equal("postgres.abcdefghijkl", builder.Username);
        Assert.Equal("p@ss@word:x", builder.Password);
        Assert.Equal(SslMode.Require, builder.SslMode);
    }

    [Fact]
    public void TransactionPoolerTurnsOffPreparedStatements()
    {
        var builder = new NpgsqlConnectionStringBuilder(DatabaseSettings.NormalizePostgres(
            "postgres://postgres.ref:secret@aws-0-eu-central-1.pooler.supabase.com:6543/postgres?sslmode=verify-full"));

        Assert.Equal(6543, builder.Port);
        Assert.Equal(0, builder.MaxAutoPrepare);
        Assert.True(builder.NoResetOnClose);
        Assert.Equal(SslMode.VerifyFull, builder.SslMode);
    }

    [Fact]
    public void BuildsFromSupabaseVariables()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:Provider"] = "Postgres",
            ["SUPABASE_DB_HOST"] = "aws-0-ap-southeast-1.pooler.supabase.com",
            ["SUPABASE_DB_USER"] = "postgres.ref",
            ["SUPABASE_DB_PASSWORD"] = "a;b=c",
        }).Build();

        var settings = DatabaseSettings.FromConfiguration(configuration);
        var builder = new NpgsqlConnectionStringBuilder(settings.ConnectionString());

        Assert.Equal(DatabaseProvider.Postgres, settings.Provider);
        Assert.Equal("aws-0-ap-southeast-1.pooler.supabase.com", builder.Host);
        Assert.Equal("postgres.ref", builder.Username);
        Assert.Equal("a;b=c", builder.Password);
        Assert.Equal(SslMode.Require, builder.SslMode);
    }

    [Fact]
    public void KeywordConnectionStringGetsSsl()
    {
        var builder = new NpgsqlConnectionStringBuilder(DatabaseSettings.NormalizePostgres("Host=db.example;Username=app;Password=x"));
        Assert.Equal(SslMode.Require, builder.SslMode);
    }
}
