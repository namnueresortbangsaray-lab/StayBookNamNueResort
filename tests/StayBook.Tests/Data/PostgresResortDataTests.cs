using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using StayBook.Context;
using StayBook.Data.Maintenance;
using StayBook.Data.Transfer;

namespace StayBook.Tests.Data;

/// <summary>The shared business-rule tests on PostgreSQL, plus what only PostgreSQL (Supabase) has.</summary>
[Collection(PostgresCollection.Name)]
public sealed class PostgresResortDataTests(PostgresDatabaseFactory factory, SqliteDatabaseFactory sqlite) : ResortDataTests(factory)
{
    [Fact]
    public async Task RowLevelSecurityIsEnabledOnEveryTable()
    {
        await using var s = await TestServices.CreateAsync(factory);
        var tables = await s.Db.Database
            .SqlQueryRaw<string>("SELECT relname AS \"Value\" FROM pg_class WHERE relkind = 'r' AND relnamespace = 'public'::regnamespace AND NOT relrowsecurity")
            .ToListAsync();
        Assert.Empty(tables);
    }

    [Fact]
    public async Task ThaiNamesSortByteWiseLikeSqlite()
    {
        await using var s = await TestServices.CreateAsync(factory);
        await s.Rooms.SaveAsync(Room("ห้อง ก", "โซน C"), null, s.Admin, default);
        await s.Rooms.SaveAsync(Room("ห้อง ข", "เรือนไม้"), null, s.Admin, default);

        // A language collation would sort โซน under ซ (before อ); SQLite and v1 compare code points (โ after อ).
        var zones = (await s.Queries.RoomsAsync()).Select(r => r.Zone).Distinct().ToList();
        Assert.Equal(zones.Order(StringComparer.Ordinal), zones);
    }

    private static Helpers.Http.RequestInput Room(string name, string zone) => TestInputs.Input(
        ("name", name), ("zone", zone), ("type", "เตียงคู่"), ("price", "500"), ("base_guests", 2L), ("max_guests", 3L));

    [Fact]
    public async Task TransferToPostgresAndBackupToSqliteKeepEveryRowAndTheStayOrder()
    {
        await using var source = await TestServices.CreateAsync(sqlite);
        var rooms = await source.Queries.RoomsAsync();
        for (var i = 0; i < 3; i++)
        {
            await source.Stays.SaveAsync(TestInputs.Stay(rooms[i].Id, ("guest_name", $"ลูกค้า ย้าย {i}"), ("phone", $"08{i}1234567")), null, source.Admin, default);
        }

        await source.Db.Database.ExecuteSqlRawAsync("UPDATE stays SET created_at = '2030-01-01T00:00:00+00:00'");
        var expected = (await source.Queries.StaysAsync()).Select(x => x.Id).ToList();
        var data = await DataSet.ReadAsync(source.Db, default);

        await using var postgres = AppDbContextOptions.CreateContext(DatabaseProvider.Postgres, await factory.CreateDatabaseAsync(), clock: null);
        await postgres.Database.MigrateAsync();
        var counts = await DataSetWriter.WriteAsync(postgres, data, truncate: true, dryRun: false, default);
        Assert.All(counts, c => Assert.Equal(c.Source, c.Target));
        Assert.Equal(expected, (await new Services.ResortQueries(postgres).StaysAsync()).Select(x => x.Id));

        var backup = Path.Combine(Directory.CreateTempSubdirectory("staybook-backup-").FullName, "backup.sqlite");
        try
        {
            await SqliteExport.ExportAsync(postgres, backup, default);
            await using var restored = AppDbContextOptions.CreateContext(DatabaseProvider.Sqlite, $"Data Source={backup};Pooling=False", clock: null);
            Assert.Equal(expected, (await new Services.ResortQueries(restored).StaysAsync()).Select(x => x.Id));
            Assert.Equal(data.Users.Count, await restored.Users.IgnoreQueryFilters().CountAsync());
            Assert.Equal(data.AuditLogs.Count, await restored.AuditLogs.CountAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(Path.GetDirectoryName(backup)!, recursive: true);
        }
    }
}
