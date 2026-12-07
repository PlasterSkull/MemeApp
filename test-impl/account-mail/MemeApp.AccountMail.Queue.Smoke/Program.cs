using MemeApp.AccountMail.Queue;
using MemeApp.Accounts;
using Microsoft.Data.Sqlite;

var directory = Path.Combine(Path.GetTempPath(), "memeapp-mail-queue-" + Guid.NewGuid());
Directory.CreateDirectory(directory);
var database = Path.Combine(directory, "queue.db");
var keys = Path.Combine(directory, "keys");
var id = Guid.NewGuid();
var now = DateTimeOffset.UtcNow;
var sender = new FakeSender { Fail = true };
using (var queue = new AccountMailQueue(database, keys))
{
    queue.Enqueue(id, false, "person@example.test", "user", "test-token-secret");
    queue.Enqueue(id, false, "person@example.test", "user", "test-token-secret");
    RejectChanged(queue, id);
    Check(await queue.ProcessOne(sender, now), "first attempt");
    Check(!await queue.ProcessOne(sender, now), "backoff");
}
using (var inspection = new SqliteConnection($"Data Source={database}"))
{
    inspection.Open();
    using var command = inspection.CreateCommand();
    command.CommandText = "SELECT Payload FROM MailQueue";
    Check(!((string)command.ExecuteScalar()!).Contains("test-token-secret"), "plaintext token in database");
}
using (var queue = new AccountMailQueue(database, keys))
{
    sender.Fail = false;
    Check(await queue.ProcessOne(sender, now.AddMinutes(2)), "restart retry");
    Check(sender.LastToken == "test-token-secret", "persistent keys");
    queue.Enqueue(id, false, "person@example.test", "user", "test-token-secret");
    RejectChanged(queue, id);
    Check(!await queue.ProcessOne(sender, now.AddDays(1)), "idempotency");
    var failed = Guid.NewGuid();
    queue.Enqueue(failed, true, "person@example.test", "user", "another-secret");
    sender.Fail = true;
    Check(await queue.ProcessOne(sender, now), "failure 1");
    Check(await queue.ProcessOne(sender, now.AddMinutes(2)), "failure 2");
    Check(await queue.ProcessOne(sender, now.AddMinutes(5)), "failure 3");
    Check(!await queue.ProcessOne(sender, now.AddDays(1)), "bounded retries");
    queue.Enqueue(failed, true, "person@example.test", "user", "another-secret");
    RejectChanged(queue, failed);

    var pending = Guid.NewGuid();
    queue.Enqueue(pending, false, "person@example.test", "user", "pending-secret");
    await queue.ProcessOne(sender, now);
    await queue.ProcessOne(sender, now.AddMinutes(2));
    var blocking = new BlockingSender();
    var finalAttempt = queue.ProcessOne(blocking, now.AddMinutes(5));
    await blocking.Started.Task;
    queue.Enqueue(pending, false, "person@example.test", "user", "pending-secret");
    using (var inspect = new SqliteConnection($"Data Source={database}"))
    {
        inspect.Open();
        using var command = inspect.CreateCommand();
        command.CommandText = "SELECT State FROM MailQueue WHERE Id = $id";
        command.Parameters.AddWithValue("$id", pending.ToString("D"));
        Check(Convert.ToInt32(command.ExecuteScalar()) == 0, "in-flight final attempt prematurely finalized");
    }
    blocking.Release.SetResult();
    await finalAttempt;
}
using (var connection = new SqliteConnection($"Data Source={database}"))
{
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = "SELECT COUNT(*) FROM MailQueue WHERE Payload IS NOT NULL";
    Check(Convert.ToInt32(command.ExecuteScalar()) == 0, "terminal payload removed");
}
Console.WriteLine("Account mail queue smoke tests passed.");

static void Check(bool value, string message)
{
    if (!value) throw new Exception(message);
}

static void RejectChanged(AccountMailQueue queue, Guid id)
{
    try
    {
        queue.Enqueue(id, false, "person@example.test", "user", "changed-secret");
        throw new Exception("changed payload accepted");
    }
    catch (InvalidOperationException ex)
    {
        Check(!ex.ToString().Contains("secret"), "conflict error leaks payload");
    }
}

sealed class BlockingSender : IAccountMailSender
{
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public async Task SendConfirmation(string address, string userId, string token, CancellationToken cancellationToken)
    {
        Started.SetResult();
        await Release.Task;
    }
    public Task SendPasswordReset(string address, string userId, string token, CancellationToken cancellationToken)
        => SendConfirmation(address, userId, token, cancellationToken);
}

sealed class FakeSender : IAccountMailSender
{
    public bool Fail { get; set; }
    public string? LastToken { get; private set; }
    public Task SendConfirmation(string address, string userId, string token, CancellationToken cancellationToken)
    {
        if (Fail) throw new Exception("provider leaked " + token);
        LastToken = token;
        return Task.CompletedTask;
    }
    public Task SendPasswordReset(string address, string userId, string token, CancellationToken cancellationToken)
        => SendConfirmation(address, userId, token, cancellationToken);
}
