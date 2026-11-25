using Microsoft.EntityFrameworkCore;
using StayBook.Context;
using StayBook.Data.Seed;
using StayBook.Data.Transfer;

namespace StayBook.Helpers.Cli;

/// <summary>
/// Copies every table between SQLite and PostgreSQL (migrating the target first), preserving ids, timestamps and the
/// insertion order of bookings. Idempotent (upsert by id); <c>--truncate</c> empties the target first.
/// </summary>
public sealed class DbTransferCommand(DatabaseSettings settings) : ICliCommand
{
    public string Name => "db:transfer";

    public string Usage => "db:transfer --from=sqlite --to=postgres [--truncate] [--dry-run]";

    public async Task<int> RunAsync(CliArguments arguments, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        var from = DatabaseSettings.ParseProvider(arguments.Option("from") ?? "sqlite");
        var to = DatabaseSettings.ParseProvider(arguments.Option("to") ?? "postgres");
        if (from == to)
        {
            await error.WriteLineAsync("Providers must be different (sqlite/postgres).");
            return 1;
        }

        var dryRun = arguments.Flag("dry-run");
        await using var source = AppDbContextOptions.CreateContext(from, settings.ConnectionString(from), clock: null);
        await using var target = AppDbContextOptions.CreateContext(to, settings.ConnectionString(to), clock: null);
        if (!dryRun)
        {
            await target.Database.MigrateAsync(cancellationToken);
        }

        var data = await DataSet.ReadAsync(source, cancellationToken);
        IReadOnlyList<TableCount> counts;
        try
        {
            counts = await DataSetWriter.WriteAsync(target, data, arguments.Flag("truncate"), dryRun, cancellationToken);
        }
        catch (DbUpdateException exception) when (DbErrors.IsDuplicate(exception))
        {
            await error.WriteLineAsync("Transfer conflicts with existing rows (for example a seeded admin or rooms). Re-run with --truncate to replace them.");
            return 1;
        }

        if (!dryRun)
        {
            await RoomCategorySync.AddMissingAsync(target, cancellationToken);
        }

        await TransferReport.WriteAsync(output, counts);
        return 0;
    }
}
