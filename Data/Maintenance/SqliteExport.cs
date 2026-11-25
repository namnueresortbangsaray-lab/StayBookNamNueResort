using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using StayBook.Context;
using StayBook.Data.Transfer;

namespace StayBook.Data.Maintenance;

/// <summary>
/// Copies every row of a database (PostgreSQL included) into a new, migrated SQLite file: the backup format on
/// PostgreSQL, readable with any SQLite tool and restorable with <c>db:transfer --from=sqlite --to=postgres</c>.
/// </summary>
public static class SqliteExport
{
    public static async Task ExportAsync(AppDbContext source, string path, CancellationToken cancellationToken)
    {
        var partial = path + ".partial";
        File.Delete(partial);
        try
        {
            var connectionString = new SqliteConnectionStringBuilder { DataSource = partial, Pooling = false }.ToString();
            await using (var target = AppDbContextOptions.CreateContext(DatabaseProvider.Sqlite, connectionString, clock: null))
            {
                await target.Database.MigrateAsync(cancellationToken);
                var data = await DataSet.ReadAsync(source, cancellationToken);
                await DataSetWriter.WriteAsync(target, data, truncate: false, dryRun: false, cancellationToken);
            }

            File.Move(partial, path, overwrite: true);
        }
        finally
        {
            File.Delete(partial);
        }
    }
}
