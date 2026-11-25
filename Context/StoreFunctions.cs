using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;

namespace StayBook.Context;

/// <summary>Database functions for LINQ queries, registered in <see cref="AppDbContext"/>.</summary>
public static class StoreFunctions
{
    /// <summary>
    /// The insertion order of a stay row (<c>StoreFunctions.RowId(s.Id)</c> → <c>"s"."rowid"</c>), which breaks ties
    /// between rows created in the same second (timestamps have second precision). On SQLite it is the implicit
    /// <c>rowid</c> (read-only, not in the model); on PostgreSQL an identity column <c>stays.rowid</c> that only the
    /// PostgreSQL model has. Only usable inside a query.
    /// </summary>
    public static long RowId(Guid key) =>
        throw new InvalidOperationException($"{nameof(RowId)} can only be used in a LINQ to Entities query.");

    internal static void Register(ModelBuilder modelBuilder, string storeType)
    {
        var mapping = new LongTypeMapping(storeType);
        modelBuilder.HasDbFunction(typeof(StoreFunctions).GetMethod(nameof(RowId))!)
            .HasTranslation(args => args[0] is ColumnExpression column
                ? new ColumnExpression("rowid", column.TableAlias, typeof(long), mapping, nullable: false)
                : throw new InvalidOperationException($"{nameof(RowId)} needs a column of the table, such as its key."));
    }
}
