using System.Net.Mail;

namespace MemeApp.Users.Contracts;

public sealed record Email
{
    public string Value { get; }

    private Email(string value)
    {
        Value = value;
    }

    public static Email New(string value) => new(value);

    public string Normalize() => Normalize(Value);

    public bool Validate() => Validate(Value);

    public static bool Validate(string? value)
    {
        if (value is not { Length: > 0 and <= 320 } ||
            value.Any(char.IsControl) ||
            !MailAddress.TryCreate(value, out var address) ||
            address.DisplayName.Length != 0 ||
            !string.Equals(
                address.Address,
                value,
                StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            return Normalize(value).Length <= 320;
        }
        catch (ArgumentException)
        {
            // Ill-formed Unicode cannot produce a lookup key.
            return false;
        }
    }

    private static string Normalize(string value) =>
        value
            .Normalize()
            .ToUpperInvariant();

    public override string ToString() => nameof(Email);
}
