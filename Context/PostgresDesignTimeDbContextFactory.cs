using Microsoft.EntityFrameworkCore.Design;

namespace StayBook.Context;

/// <summary>Lets <c>dotnet ef</c> build the PostgreSQL model without a running host or database.</summary>
public sealed class PostgresDesignTimeDbContextFactory : IDesignTimeDbContextFactory<PostgresAppDbContext>
{
    public PostgresAppDbContext CreateDbContext(string[] args) =>
        (PostgresAppDbContext)AppDbContextOptions.CreateContext(DatabaseProvider.Postgres, "Host=localhost;Database=staybook", clock: null);
}
