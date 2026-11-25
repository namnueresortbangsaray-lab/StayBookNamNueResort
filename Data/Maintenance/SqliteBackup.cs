using System.Globalization;
using Microsoft.Data.Sqlite;
using StayBook.Context;

namespace StayBook.Data.Maintenance;

/// <summary>
/// Backups as SQLite files in the backups folder, keeping the newest <c>keep</c> files (v1 <c>db:backup</c>): an online
/// <c>VACUUM INTO</c> copy on SQLite, a full export (<see cref="SqliteExport"/>) on PostgreSQL.
/// </summary>
public static class SqliteBackup
{
    public static Task<string> CreateAsync(string connectionString, string folder, int keep, TimeProvider time, CancellationToken cancellationToken) =>
        CreateAsync(DatabaseProvider.Sqlite, connectionString, folder, keep, time, cancellationToken);

    public static async Task<string> CreateAsync(DatabaseProvider provider, string connectionString, string folder, int keep, TimeProvider time, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        var path = Path.GetFullPath(Path.Combine(folder, $"stay-book-{time.GetUtcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.sqlite"));
        if (provider == DatabaseProvider.Sqlite)
        {
            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "VACUUM INTO $path";
            command.Parameters.AddWithValue("$path", path);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        else
        {
            await using var source = AppDbContextOptions.CreateContext(provider, connectionString, clock: null);
            await SqliteExport.ExportAsync(source, path, cancellationToken);
        }

        foreach (var old in Directory.GetFiles(folder, "stay-book-*.sqlite").OrderDescending(StringComparer.Ordinal).Skip(Math.Max(1, keep)))
        {
            File.Delete(old);
        }

        return File.Exists(path) ? path : throw new InvalidOperationException("Backup was not created.");
    }
}
