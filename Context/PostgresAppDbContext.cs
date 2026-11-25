using Microsoft.EntityFrameworkCore;

namespace StayBook.Context;

/// <summary>
/// <see cref="AppDbContext"/> on PostgreSQL (Supabase). A type of its own only so that EF keeps the PostgreSQL
/// migrations (<c>Data/Migrations/Postgres</c>) apart from the SQLite ones in the same assembly; the model is the same
/// apart from the provider differences set in <see cref="AppDbContext"/>.
/// </summary>
public sealed class PostgresAppDbContext(DbContextOptions<PostgresAppDbContext> options) : AppDbContext(options);
