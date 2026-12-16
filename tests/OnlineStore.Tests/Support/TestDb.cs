using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Data;

namespace OnlineStore.Tests.Support;

/// <summary>
/// The real <see cref="ApplicationDbContext"/> model on an in-memory SQLite database.
/// Two small changes make the SQL Server model work on SQLite:
/// money columns are stored as REAL (SQLite can't add up decimals in queries), and row versions get a value on insert.
/// Concurrency between two checkouts is not tested here: that needs SQL Server.
/// </summary>
public sealed class TestDb : IDisposable
{
    private readonly SqliteConnection connection;

    public TestDb()
    {
        connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        using var db = NewContext();
        db.Database.EnsureCreated();
    }

    public ApplicationDbContext NewContext() =>
        new SqliteAppDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);

    public void Dispose() => connection.Dispose();

    private sealed class SqliteAppDbContext(DbContextOptions<ApplicationDbContext> options) : ApplicationDbContext(options)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder b)
        {
            base.ConfigureConventions(b);
            b.Properties<decimal>().HaveConversion<double>();
            b.Properties<decimal?>().HaveConversion<double?>();
        }

        protected override void OnModelCreating(ModelBuilder b)
        {
            base.OnModelCreating(b);
            foreach (var p in b.Model.GetEntityTypes().SelectMany(t => t.GetProperties()))
                if (p.ClrType == typeof(byte[]) && p.IsConcurrencyToken)
                    p.SetDefaultValueSql("randomblob(8)");
        }
    }
}
