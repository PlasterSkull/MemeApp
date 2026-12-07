using ActualLab.Fusion.Authentication;
using ActualLab.Fusion.Authentication.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using MemeApp.Users.Core;

var password = Environment.GetEnvironmentVariable("FIXTURE_PASSWORD") ?? throw new Exception("missing password");
var marker = Environment.GetEnvironmentVariable("FIXTURE_MARKER") ?? throw new Exception("missing marker");
var address = Environment.GetEnvironmentVariable("FIXTURE_DB_IP") ?? throw new Exception("missing address");
var cs = new NpgsqlConnectionStringBuilder { Host = address, Database = "fixture", Username = "fixture", Password = password, Pooling = false }.ConnectionString;
var services = new ServiceCollection();
services.AddLogging();
services.AddDbContextFactory<UsersDbContext>(o => o.UseNpgsql(cs));
services.AddFusion().AddDbAuthService<UsersDbContext, DbSessionInfo, DbMemeUser, long>();
await using var provider = services.BuildServiceProvider();
var repo = new DbUserRepo(new(), provider);
var version = typeof(DbUserRepo<UsersDbContext, DbMemeUser, long>).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false).Cast<System.Reflection.AssemblyInformationalVersionAttribute>().Single().InformationalVersion;
if (!version.StartsWith("12.4.6", StringComparison.Ordinal)) throw new Exception($"unexpected ActualLab assembly {version}");
Console.WriteLine($"PASS ActualLab repository assembly informational version={version}");
await using (var conn = new NpgsqlConnection(cs)) {
 await conn.OpenAsync();
 await using var endpoint = new NpgsqlCommand("SELECT host(inet_server_addr()), current_database(), current_user", conn);
 await using (var reader = await endpoint.ExecuteReaderAsync()) {
  await reader.ReadAsync(); if (reader.GetString(0) != address || reader.GetString(1) != "fixture" || reader.GetString(2) != "fixture") throw new Exception("endpoint mismatch");
 }
 await using var verify = new NpgsqlCommand("SELECT shobj_description(oid, 'pg_database') FROM pg_database WHERE datname=current_database()", conn);
 if ((string?)await verify.ExecuteScalarAsync() != marker) throw new Exception("marker mismatch");
 Console.WriteLine("PASS marker verified on same open connection before DDL");
 await using var fusion = new UsersDbContext(new DbContextOptionsBuilder<UsersDbContext>().UseNpgsql(conn).Options);
 if (!await fusion.Database.EnsureCreatedAsync()) throw new Exception("not empty");
 await using var identity = new IdentityContext(new DbContextOptionsBuilder<IdentityContext>().UseNpgsql(conn).Options);
 await using var ddl = new NpgsqlCommand(identity.Database.GenerateCreateScript(), conn);
 await ddl.ExecuteNonQueryAsync();
 var entity = fusion.Model.FindEntityType(typeof(DbMemeUser)) ?? throw new Exception("fusion metadata missing");
 using var quote = new NpgsqlCommandBuilder();
 var table = quote.QuoteIdentifier(entity.GetTableName()!);
 var schema = quote.QuoteIdentifier(entity.GetSchema()!);
 var pk = quote.QuoteIdentifier(entity.FindProperty("Id")!.GetColumnName());
 await using var fk = new NpgsqlCommand($"ALTER TABLE \"Links\" ADD CONSTRAINT fixture_fusion_fk FOREIGN KEY (\"FusionId\") REFERENCES {schema}.{table} ({pk}) ON DELETE RESTRICT", conn);
 await fk.ExecuteNonQueryAsync();
 await using var imm = new NpgsqlCommand("CREATE FUNCTION fixture_immutable_link() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'immutable fixture link'; END $$; CREATE TRIGGER fixture_immutable_link BEFORE UPDATE OR DELETE ON \"Links\" FOR EACH ROW EXECUTE FUNCTION fixture_immutable_link()", conn);
 await imm.ExecuteNonQueryAsync();
 Console.WriteLine("PASS link DDL: identity FK, fusion FK, unique IDs, immutable link trigger");
}
async Task<string[]> Observe() {
 await using var f = new UsersDbContext(new DbContextOptionsBuilder<UsersDbContext>().UseNpgsql(cs).Options);
 await using var i = new IdentityContext(new DbContextOptionsBuilder<IdentityContext>().UseNpgsql(cs).Options);
 var users = await f.Users.AsNoTracking().Select(x => x.Id).ToArrayAsync();
 var ids = await f.UserIdentities.AsNoTracking().Select(x => new { x.Id, x.DbUserId, x.Secret }).ToArrayAsync();
 var accounts = await i.Users.AsNoTracking().Select(x => x.Id).ToArrayAsync();
 var links = await i.Links.AsNoTracking().Select(x => new { x.IdentityId, x.FusionId }).ToArrayAsync();
 return users.Select(x => $"F:{x}").Concat(ids.Select(x => $"FI:{x.Id}:{x.Secret}:{x.DbUserId}")).Concat(accounts.Select(x => $"I:{x}")).Concat(links.Select(x => $"L:{x.IdentityId}:{x.FusionId}")).OrderBy(x => x, StringComparer.Ordinal).ToArray();
}
void AssertState(string name, string[] actual, IEnumerable<string> expected) {
 if (!actual.SequenceEqual(expected.OrderBy(x => x, StringComparer.Ordinal))) throw new Exception($"{name}: {string.Join(',',actual)}");
 Console.WriteLine($"PASS {name}: {string.Join(',', actual)}");
}
var committed = new List<string>();
foreach (var mode in new[] { "commit", "rollback", "fault" }) {
 await using var conn = new NpgsqlConnection(cs); await conn.OpenAsync();
 await using var f = new UsersDbContext(new DbContextOptionsBuilder<UsersDbContext>().UseNpgsql(conn).Options);
 await using var tx = await f.Database.BeginTransactionAsync();
 var sc = new ServiceCollection(); sc.AddLogging();
 sc.AddDbContext<IdentityContext>(o => o.UseNpgsql(conn));
 sc.AddIdentityCore<IdentityUser>().AddEntityFrameworkStores<IdentityContext>();
 await using var sp = sc.BuildServiceProvider(); await using var scope = sp.CreateAsyncScope();
 var i = scope.ServiceProvider.GetRequiredService<IdentityContext>();
 await i.Database.UseTransactionAsync(tx.GetDbTransaction());
 var manager = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
 var pending = new List<string>();
 var faultSeen = false;
 try {
 foreach (var n in new[] { 1, 2 }) {
  var key = $"{mode}-identity-{n}";
  var account = new IdentityUser { Id = key, UserName = key, Email = key + "@invalid.example" };
  var result = await manager.CreateAsync(account, "Synthetic!Password123");
  if (!result.Succeeded) throw new Exception("Identity create: " + string.Join(';', result.Errors.Select(x => x.Code)));
  await repo.Create(f, new User(key).WithIdentity(new UserIdentity("identity", key), "synthetic"), CancellationToken.None);
  var user = f.Users.Local.Last();
  if (user.Id <= 0) throw new Exception("fusion id invalid");
  i.Links.Add(new Link { IdentityId = key, FusionId = user.Id }); await i.SaveChangesAsync();
   pending.AddRange(new[] { $"F:{user.Id}", $"FI:identity/{key}:synthetic:{user.Id}", $"I:{key}", $"L:{key}:{user.Id}" });
   if (mode == "fault" && n == 1) {
    if (!await i.Users.AnyAsync(x => x.Id == key) || !await f.Users.AnyAsync(x => x.Id == user.Id) ||
        !await f.UserIdentities.AnyAsync(x => x.DbUserId == user.Id) ||
        !await i.Links.AnyAsync(x => x.IdentityId == key && x.FusionId == user.Id))
     throw new Exception("four writes not visible within transaction before fault");
    Console.WriteLine($"PASS post-write fault: all four kinds visible inside transaction identity={key} fusion={user.Id}");
    throw new InjectedFault();
   }
 }
 } catch (InjectedFault) { faultSeen = true; }
 if (faultSeen != (mode == "fault")) throw new Exception("fault not observed as expected");
 Console.WriteLine($"PASS {mode} fault observed={faultSeen}");
 AssertState($"{mode} precommit observer", await Observe(), committed);
 if (mode == "commit") { await tx.CommitAsync(); committed.AddRange(pending); } else await tx.RollbackAsync();
  AssertState($"{mode} post observer", await Observe(), committed);
  if (mode == "fault") {
   var observed = await Observe();
   if (pending.Any(observed.Contains)) throw new Exception("faulted exact records remain");
   Console.WriteLine($"PASS post-write rollback exact records absent: {string.Join(',', pending)}");
  }
}
// Inject at the second SaveChanges entry, only after the first completed.
{
 const string key = "internal-save-fault-identity";
 var interceptor = new BetweenSavesFault();
 long fusionId;
 await using var conn = new NpgsqlConnection(cs); await conn.OpenAsync();
 await using var f = new UsersDbContext(new DbContextOptionsBuilder<UsersDbContext>().UseNpgsql(conn).AddInterceptors(interceptor).Options);
 await using var tx = await f.Database.BeginTransactionAsync();
 var sc = new ServiceCollection(); sc.AddLogging();
 sc.AddDbContext<IdentityContext>(o => o.UseNpgsql(conn));
 sc.AddIdentityCore<IdentityUser>().AddEntityFrameworkStores<IdentityContext>();
 await using var sp = sc.BuildServiceProvider(); await using var scope = sp.CreateAsyncScope();
 var i = scope.ServiceProvider.GetRequiredService<IdentityContext>();
 await i.Database.UseTransactionAsync(tx.GetDbTransaction());
 var manager = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
 var result = await manager.CreateAsync(new IdentityUser { Id = key, UserName = key }, "Synthetic!Password123");
 if (!result.Succeeded) throw new Exception("Identity create failed");
 var expected = false;
 try {
  await repo.Create(f, new User(key).WithIdentity(new UserIdentity("identity", key), "synthetic"), CancellationToken.None);
 } catch (BetweenSavesExpectedException) { expected = true; }
 if (!expected || interceptor.Completed != 1 || interceptor.Started != 2) throw new Exception("expected internal save boundary not reached");
  fusionId = f.Users.Local.Single().Id;
  if (fusionId <= 0) throw new Exception("first save did not assign fusion id");
  if (!await f.Users.AsNoTracking().AnyAsync(x => x.Id == fusionId) ||
      !await i.Users.AsNoTracking().AnyAsync(x => x.Id == key) ||
      await f.UserIdentities.AsNoTracking().AnyAsync(x => x.DbUserId == fusionId) ||
      await i.Links.AsNoTracking().AnyAsync(x => x.IdentityId == key))
   throw new Exception("unexpected records at internal fault boundary");
 Console.WriteLine($"PASS expected internal fault: first save completed, second started, fusion id={fusionId}");
 AssertState("internal fault pre-rollback independent observer", await Observe(), committed);
 await tx.RollbackAsync();
 var observed = await Observe();
 AssertState("internal fault post-rollback independent observer", observed, committed);
 if (observed.Contains($"I:{key}") || observed.Contains($"F:{fusionId}") ||
     observed.Any(x => x.StartsWith($"FI:identity/{key}:", StringComparison.Ordinal)) ||
     observed.Any(x => x.StartsWith($"L:{key}:", StringComparison.Ordinal) || x.EndsWith($":{fusionId}", StringComparison.Ordinal) && x.StartsWith("L:", StringComparison.Ordinal)))
  throw new Exception("faulted identity, fusion user, identity or mapping remains");
  Console.WriteLine("PASS rollback removed Identity and Fusion user; FusionIdentity and mapping were not yet saved at this fault boundary");
}
// Two independent transactions race on the same immutable Identity ID.
var ready = 0;
var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
async Task<(bool Won, long Id)> Race(int n) {
 await using var conn = new NpgsqlConnection(cs); await conn.OpenAsync();
 await using var f = new UsersDbContext(new DbContextOptionsBuilder<UsersDbContext>().UseNpgsql(conn).Options);
 await using var tx = await f.Database.BeginTransactionAsync();
 var sc = new ServiceCollection(); sc.AddLogging(); sc.AddDbContext<IdentityContext>(o => o.UseNpgsql(conn));
 sc.AddIdentityCore<IdentityUser>().AddEntityFrameworkStores<IdentityContext>();
 await using var sp = sc.BuildServiceProvider(); await using var scope = sp.CreateAsyncScope();
 var i = scope.ServiceProvider.GetRequiredService<IdentityContext>(); await i.Database.UseTransactionAsync(tx.GetDbTransaction());
 var manager = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
 if (Interlocked.Increment(ref ready) == 2) gate.SetResult(); await gate.Task;
 try {
  var result = await manager.CreateAsync(new IdentityUser { Id = "race-id", UserName = "race-name-" + n }, "Synthetic!Password123");
  if (!result.Succeeded) throw new Exception("unexpected Identity rejection: " + string.Join(';', result.Errors.Select(x => x.Code)));
  await repo.Create(f, new User("race-" + n).WithIdentity(new UserIdentity("identity", "race-id"), "synthetic"), CancellationToken.None);
  var id = f.Users.Local.Single().Id;
  i.Links.Add(new Link { IdentityId = "race-id", FusionId = id }); await i.SaveChangesAsync();
  await tx.CommitAsync(); return (true, id);
 } catch (DbUpdateException e) when (e.InnerException is PostgresException pg && pg.SqlState == "23505") {
  await tx.RollbackAsync(); Console.WriteLine("PASS race loser SQLSTATE 23505"); return (false, 0);
 }
}
var race = await Task.WhenAll(Race(1), Race(2));
if (race.Count(x => x.Won) != 1) throw new Exception("race expected exactly one winner");
var winner = race.Single(x => x.Won).Id;
committed.AddRange(new[] { $"F:{winner}", $"FI:identity/race-id:synthetic:{winner}", "I:race-id", $"L:race-id:{winner}" });
AssertState("concurrent ID uniqueness observer", await Observe(), committed);
sealed class InjectedFault : Exception;
sealed class BetweenSavesExpectedException : Exception;
sealed class BetweenSavesFault : SaveChangesInterceptor {
 public int Started { get; private set; }
 public int Completed { get; private set; }
 public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) {
  Started++;
  if (Started == 2 && Completed == 1) throw new BetweenSavesExpectedException();
  return base.SavingChangesAsync(eventData, result, cancellationToken);
 }
 public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default) {
  Completed++;
  return base.SavedChangesAsync(eventData, result, cancellationToken);
 }
}
sealed class Link { public string IdentityId { get; set; } = ""; public long FusionId { get; set; } }
sealed class IdentityContext(DbContextOptions<IdentityContext> options) : IdentityDbContext<IdentityUser>(options) {
 public DbSet<Link> Links => Set<Link>();
 protected override void OnModelCreating(ModelBuilder b) { base.OnModelCreating(b); b.Entity<Link>().HasKey(x => x.IdentityId); b.Entity<Link>().HasIndex(x => x.FusionId).IsUnique(); b.Entity<Link>().HasOne<IdentityUser>().WithOne().HasForeignKey<Link>(x => x.IdentityId).OnDelete(DeleteBehavior.Restrict); }
}
