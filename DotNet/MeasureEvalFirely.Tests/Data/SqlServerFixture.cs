using LantanaGroup.Link.MeasureEvalFirely.Data;
using Link.LocalDev;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Data;

/// <summary>
/// A SQL Server container shared by the tests that need a database. Each test uses a database of its own.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _container = new MsSqlBuilder(DevStackImages.SqlServer.Reference).Build();

    public Task InitializeAsync()
    {
        return _container.StartAsync();
    }

    public Task DisposeAsync()
    {
        return _container.DisposeAsync().AsTask();
    }

    public DbContextOptions<MeasureEvalFirelyDbContext> CreateOptions(string databaseName)
    {
        var connection = new SqlConnectionStringBuilder(_container.GetConnectionString()) { InitialCatalog = databaseName };
        return new DbContextOptionsBuilder<MeasureEvalFirelyDbContext>().UseSqlServer(connection.ConnectionString).Options;
    }

    public async Task<MeasureEvalFirelyDbContext> CreateDatabaseAsync(string databaseName)
    {
        var database = new MeasureEvalFirelyDbContext(CreateOptions(databaseName));
        await database.Database.MigrateAsync();
        return database;
    }
}

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SQL Server";
}
