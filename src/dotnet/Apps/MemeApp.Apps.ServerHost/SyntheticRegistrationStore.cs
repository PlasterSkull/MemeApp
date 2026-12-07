using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;

namespace MemeApp.Apps.ServerHost;

// Disposable process-local synthetic data only. This is not a production account store.
internal sealed class SyntheticRegistrationStore : IDisposable
{
    private readonly object _gate = new();
    private readonly SqliteConnection _db = new("Data Source=:memory:");

    public SyntheticRegistrationStore()
    {
        _db.Open();
        using var cmd = _db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE challenges (email TEXT PRIMARY KEY, session TEXT NOT NULL, code TEXT NOT NULL, expires INTEGER NOT NULL);
            CREATE TABLE accounts (email TEXT PRIMARY KEY, login TEXT NOT NULL UNIQUE, password_hash TEXT NOT NULL);
            """;
        cmd.ExecuteNonQuery();
    }

    private static string Normalize(string email) => email.Trim().ToLowerInvariant();

    private static bool ValidEmail(string email) =>
        email.Length <= 200 && Regex.IsMatch(email, @"^[a-z0-9][a-z0-9._+-]{0,63}@[a-z0-9-]+(?:\.[a-z0-9-]+)*\.invalid$", RegexOptions.CultureInvariant);

    public string Request(string session, string input)
    {
        string email = Normalize(input);
        if (!ValidEmail(email))
        {
            return "Use a synthetic address ending in .invalid.";
        }

        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                DELETE FROM challenges WHERE expires <= $now;
                INSERT OR IGNORE INTO challenges(email, session, code, expires)
                SELECT $email, $session, $code, $expiry WHERE NOT EXISTS (SELECT 1 FROM accounts WHERE email = $email);
                """;
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            cmd.Parameters.AddWithValue("$email", email);
            cmd.Parameters.AddWithValue("$session", session);
            cmd.Parameters.AddWithValue("$code", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));
            cmd.Parameters.AddWithValue("$expiry", DateTimeOffset.UtcNow.AddMinutes(15).ToUnixTimeSeconds());
            cmd.ExecuteNonQuery();
        }
        return "If eligible, a synthetic code is available in this browser's mailbox.";
    }

    public string Mailbox(string session)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT email, code FROM challenges WHERE session = $session AND expires > $now ORDER BY email";
            cmd.Parameters.AddWithValue("$session", session);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            using var reader = cmd.ExecuteReader();
            var result = new StringBuilder();
            while (reader.Read())
            {
                result.AppendLine($"{reader.GetString(0)}: {reader.GetString(1)}");
            }
            return result.Length == 0 ? "(empty)" : result.ToString();
        }
    }

    public string Complete(string session, string emailInput, string code, string loginInput, string password)
    {
        string email = Normalize(emailInput);
        string login = loginInput.Trim().ToLowerInvariant();
        if (!ValidEmail(email) || !Regex.IsMatch(login, @"^[a-z0-9_]{3,32}$") || password.Length is < 12 or > 128)
        {
            return "Use a .invalid email, a 3–32 character synthetic login and a 12–128 character synthetic password.";
        }

        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            using var consume = _db.CreateCommand();
            consume.Transaction = tx;
            consume.CommandText = "DELETE FROM challenges WHERE email=$email AND session=$session AND code=$code AND expires>$now";
            consume.Parameters.AddWithValue("$email", email);
            consume.Parameters.AddWithValue("$session", session);
            consume.Parameters.AddWithValue("$code", code.Trim().ToUpperInvariant());
            consume.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            if (consume.ExecuteNonQuery() != 1)
            {
                return "Invalid, expired or already used code.";
            }

            try
            {
                using var insert = _db.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = "INSERT INTO accounts(email, login, password_hash) VALUES ($email, $login, $hash)";
                insert.Parameters.AddWithValue("$email", email);
                insert.Parameters.AddWithValue("$login", login);
                insert.Parameters.AddWithValue("$hash", new PasswordHasher<object>().HashPassword(new object(), password));
                insert.ExecuteNonQuery();
                tx.Commit();
                return "Synthetic account created. No sign-in or real account was created.";
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                return "Synthetic login or email is already in use; the code remains valid.";
            }
        }
    }

    public void Dispose() => _db.Dispose();
}
