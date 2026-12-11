using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using MemeApp.Users.Contracts;

var assembly = Assembly.Load("MemeApp.Users.Core");
var contextType = assembly.GetType("MemeApp.Users.Core.UsersDbContext", throwOnError: true)!;
var settingsType = assembly.GetType("MemeApp.Users.Core.DbMemeUserSettings", throwOnError: true)!;
var id = settingsType.GetProperty("MemeUserId")!;

DbContext CreateContext(Action<DbContextOptionsBuilder> configure)
{
    var builderType = typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType);
    var builder = (DbContextOptionsBuilder)Activator.CreateInstance(builderType)!;
    configure(builder);
    return (DbContext)Activator.CreateInstance(contextType, builder.Options)!;
}

void Assert(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
    Console.WriteLine("PASS: " + message);
}

void CheckModel(DbContext context, string provider)
{
    var entity = context.Model.FindEntityType(settingsType)!;
    var key = entity.FindPrimaryKey();
    Assert(key is not null && key.Properties.Count == 1 && key.Properties[0].Name == "MemeUserId",
        $"{provider}: settings primary key is exactly MemeUserId");
    Assert(entity.FindProperty("MemeUserId")!.ValueGenerated == ValueGenerated.Never,
        $"{provider}: user ID is supplied, not generated");
}

object NewSettings(long userId)
{
    var entity = Activator.CreateInstance(settingsType)!;
    id.SetValue(entity, userId);
    return entity;
}

using var connection = new SqliteConnection("Data Source=:memory:");
connection.Open();
void Sqlite(DbContextOptionsBuilder builder) => builder.UseSqlite(connection);
using (var context = CreateContext(Sqlite))
{
    CheckModel(context, "SQLite");
    context.Database.EnsureCreated();
    context.Add(NewSettings(101));
    context.Add(NewSettings(202));
    context.SaveChanges();
}

using (var context = CreateContext(Sqlite))
{
    Assert(context.Find(settingsType, 101L) is not null, "Find retrieves first user's settings");
    Assert(context.Find(settingsType, 202L) is not null, "Find retrieves second user's settings");
    Assert(context.Find(settingsType, 303L) is null, "Find does not return another user's settings");
    settingsType.GetProperty("Theme")!.SetValue(context.Find(settingsType, 202L), Theme.Dark);
    var first = context.Find(settingsType, 101L)!;
    context.Remove(first);
    context.SaveChanges();
}

using (var context = CreateContext(Sqlite))
{
    Assert(context.Find(settingsType, 101L) is null, "deleted settings stay absent");
    Assert(context.Find(settingsType, 202L) is not null, "deleting one user does not delete another");
    Assert((Theme)settingsType.GetProperty("Theme")!.GetValue(context.Find(settingsType, 202L))! == Theme.Dark,
        "updated theme persists for the correct user");
}

using (var context = CreateContext(Sqlite))
{
    context.Add(NewSettings(202));
    try
    {
        context.SaveChanges();
        throw new Exception("Duplicate key unexpectedly persisted");
    }
    catch (DbUpdateException)
    {
        Console.WriteLine("PASS: duplicate user settings rejected by SQLite");
    }
}

// Model construction only: no connection to a PostgreSQL server is made.
using (var context = CreateContext(b => b.UseNpgsql("Host=localhost;Database=synthetic;Username=synthetic;Password=synthetic")))
    CheckModel(context, "Npgsql");
