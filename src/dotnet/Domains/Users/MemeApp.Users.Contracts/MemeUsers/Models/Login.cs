namespace MemeApp.Users.Contracts;

public sealed record Login
{
    public string Value { get; }

    private Login(string value)
    {
        Value = value;
    }

    public static Login New(string value) => new(value);

    public string Normalize() => Value.ToUpperInvariant();

    public bool Validate() => Validate(Value);

    public static bool Validate(string? value) =>
        value is { Length: > 0 and <= 256 } &&
        value.All(character =>
            char.IsAsciiLetterOrDigit(character) ||
            character == '_');
}
