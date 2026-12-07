using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

var password = Environment.GetEnvironmentVariable("SPIKE_PASSWORD")
    ?? throw new InvalidOperationException("Missing synthetic password.");
var connectionString = new NpgsqlConnectionStringBuilder
{
    Host = "db", Database = "spike", Username = "spike", Password = password,
    Pooling = false, Timeout = 10
}.ConnectionString;

await using (var setup = new NpgsqlConnection(connectionString))
{
    await setup.OpenAsync();
    await using var command = new NpgsqlCommand(
        "CREATE TABLE alpha (id integer PRIMARY KEY); CREATE TABLE beta (id integer PRIMARY KEY)", setup);
    await command.ExecuteNonQueryAsync();
}

await Scenario(1, commit: true);
await Check(1, alpha: 1, beta: 1, "commit");
await Scenario(2, commit: false);
await Check(2, alpha: 0, beta: 0, "rollback");
await NegativeControl();
await Check(3, alpha: 0, beta: 1, "negative control");
Console.WriteLine("PASS: committed both, rolled back both, and detected the unenlisted write.");

async Task Scenario(int id, bool commit)
{
    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync();
    var alphaOptions = new DbContextOptionsBuilder<AlphaContext>().UseNpgsql(connection).Options;
    var betaOptions = new DbContextOptionsBuilder<BetaContext>().UseNpgsql(connection).Options;
    await using var alpha = new AlphaContext(alphaOptions);
    await using var beta = new BetaContext(betaOptions);
    await using var transaction = await alpha.Database.BeginTransactionAsync();
    await beta.Database.UseTransactionAsync(transaction.GetDbTransaction());
    alpha.Rows.Add(new Alpha { Id = id });
    beta.Rows.Add(new Beta { Id = id });
    await alpha.SaveChangesAsync();
    await beta.SaveChangesAsync();
    if (commit)
        await transaction.CommitAsync();
    else
        await transaction.RollbackAsync();
}

async Task NegativeControl()
{
    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync();
    await using var alpha = new AlphaContext(new DbContextOptionsBuilder<AlphaContext>().UseNpgsql(connection).Options);
    await using var beta = new BetaContext(new DbContextOptionsBuilder<BetaContext>().UseNpgsql(connectionString).Options);
    await using var transaction = await alpha.Database.BeginTransactionAsync();
    alpha.Rows.Add(new Alpha { Id = 3 });
    await alpha.SaveChangesAsync();
    beta.Rows.Add(new Beta { Id = 3 });
    await beta.SaveChangesAsync();
    await transaction.RollbackAsync();
}

async Task Check(int id, long alpha, long beta, string label)
{
    // A fresh physical connection observes only committed state, independently of both EF contexts.
    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand(
        "SELECT (SELECT count(*) FROM alpha WHERE id = $1), (SELECT count(*) FROM beta WHERE id = $1)", connection);
    command.Parameters.AddWithValue(id);
    await using var reader = await command.ExecuteReaderAsync();
    await reader.ReadAsync();
    var actualAlpha = reader.GetInt64(0);
    var actualBeta = reader.GetInt64(1);
    if (actualAlpha != alpha || actualBeta != beta)
        throw new InvalidOperationException($"{label}: expected ({alpha},{beta}), got ({actualAlpha},{actualBeta}).");
    Console.WriteLine($"PASS {label}: alpha={actualAlpha}, beta={actualBeta}");
}

public sealed class Alpha { public int Id { get; set; } }
public sealed class Beta { public int Id { get; set; } }

public sealed class AlphaContext(DbContextOptions<AlphaContext> options) : DbContext(options)
{
    public DbSet<Alpha> Rows => Set<Alpha>();
    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Alpha>().ToTable("alpha").HasKey(x => x.Id);
        builder.Entity<Alpha>().Property(x => x.Id).HasColumnName("id");
    }
}

public sealed class BetaContext(DbContextOptions<BetaContext> options) : DbContext(options)
{
    public DbSet<Beta> Rows => Set<Beta>();
    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Beta>().ToTable("beta").HasKey(x => x.Id);
        builder.Entity<Beta>().Property(x => x.Id).HasColumnName("id");
    }
}
