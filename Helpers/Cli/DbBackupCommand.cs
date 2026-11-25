using Microsoft.Extensions.Options;
using StayBook.Context;
using StayBook.Data.Maintenance;
using StayBook.Helpers.Options;

namespace StayBook.Helpers.Cli;

public sealed class DbBackupCommand(DatabaseSettings settings, IOptions<StorageOptions> storage, IOptions<BackupOptions> backup, TimeProvider time) : ICliCommand
{
    public string Name => "db:backup";

    public string Usage => "db:backup   (SQLite file in storage/backups: VACUUM INTO, or a full export on Postgres; keeps BACKUP_KEEP files)";

    public async Task<int> RunAsync(CliArguments arguments, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        var path = await SqliteBackup.CreateAsync(settings.Provider, settings.ConnectionString(), storage.Value.BackupsPath, backup.Value.Keep, time, cancellationToken);
        await output.WriteLineAsync(path);
        return 0;
    }
}
