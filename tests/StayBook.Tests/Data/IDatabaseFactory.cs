using StayBook.Context;

namespace StayBook.Tests.Data;

/// <summary>Creates an empty database per test.</summary>
public interface IDatabaseFactory
{
    DatabaseProvider Provider { get; }

    Task<string> CreateDatabaseAsync();
}
