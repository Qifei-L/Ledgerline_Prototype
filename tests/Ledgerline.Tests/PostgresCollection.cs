using Xunit;

namespace Ledgerline.Tests;

/// <summary>
/// Serializes test classes that hit the shared local PostgreSQL 15 instance
/// so parallel xUnit workers never race on schema creation or seeded data.
/// </summary>
[CollectionDefinition("Postgres", DisableParallelization = true)]
public sealed class PostgresCollection;
