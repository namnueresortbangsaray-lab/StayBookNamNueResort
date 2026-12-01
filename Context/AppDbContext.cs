using System.Linq.Expressions;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using StayBook.Context.Conversions;
using StayBook.Models.Entities;

namespace StayBook.Context;

/// <summary>
/// The application's EF Core context. On SQLite it is used as is; on PostgreSQL through
/// <see cref="PostgresAppDbContext"/>, which builds the same model with native column types.
/// </summary>
public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    protected AppDbContext(DbContextOptions options)
        : base(options)
    {
    }

    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<RoomZone> RoomZones => Set<RoomZone>();
    public DbSet<RoomType> RoomTypes => Set<RoomType>();
    public DbSet<Guest> Guests => Set<Guest>();
    public DbSet<Stay> Stays => Set<Stay>();
    public DbSet<CheckoutInspection> CheckoutInspections => Set<CheckoutInspection>();
    public DbSet<Feedback> Feedbacks => Set<Feedback>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<StayIdPhoto> StayIdPhotos => Set<StayIdPhoto>();
    public DbSet<Suggestion> Suggestions => Set<Suggestion>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var postgres = Database.IsNpgsql();
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        StoreFunctions.Register(modelBuilder, postgres ? "bigint" : "INTEGER");

        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                property.SetColumnName(ToSnakeCase(property.Name));
                var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                if (postgres)
                {
                    // Byte order like SQLite's BINARY collation: the same sort order (v1 parity for Thai names,
                    // whose leading vowels a language collation would skip), and lower() folds ASCII only, as on SQLite.
                    if (type == typeof(string))
                    {
                        property.SetCollation("C");
                    }
                }
                else if (type == typeof(Guid))
                {
                    property.SetValueConverter(new LowercaseGuidConverter());
                }
                else if (type == typeof(DateTimeOffset))
                {
                    property.SetValueConverter(new UtcTimestampConverter());
                }
            }

            if (typeof(ISoftDeletable).IsAssignableFrom(entity.ClrType))
            {
                var row = Expression.Parameter(entity.ClrType, "row");
                var notDeleted = Expression.Equal(
                    Expression.Property(row, nameof(ISoftDeletable.DeletedAt)),
                    Expression.Constant(null, typeof(DateTimeOffset?)));
                modelBuilder.Entity(entity.ClrType).HasQueryFilter(Expression.Lambda(notDeleted, row));
            }
        }

        if (postgres)
        {
            // uuid, timestamptz, date and boolean are native; the audit JSON is jsonb, as in the v1 PostgreSQL schema.
            modelBuilder.Entity<AuditLog>().Property(a => a.BeforeJson).HasColumnType("jsonb").UseCollation(null);
            modelBuilder.Entity<AuditLog>().Property(a => a.AfterJson).HasColumnType("jsonb").UseCollation(null);

            // SQLite's implicit rowid as an explicit identity column (see StoreFunctions.RowId): set by the database
            // on insert, never written by EF and not part of any DTO.
            var rowId = modelBuilder.Entity<Stay>().Property<long>("RowId").HasColumnName("rowid").ValueGeneratedOnAdd().UseIdentityAlwaysColumn();
            rowId.Metadata.SetBeforeSaveBehavior(PropertySaveBehavior.Ignore);
            rowId.Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
        }
    }

    private static string ToSnakeCase(string name)
    {
        var builder = new StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c) && i > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }
}
