namespace MemeApp.Users.Contracts;

public sealed record Password
{
    public string Value { get; }

    private Password(string value)
    {
        Value = value;
    }

    public static Password New(string value) => new(value);

    public bool Validate() => Validate(Value);

    public static bool Validate(string? value) => value is { Length: >= 12 and <= 128 };

    public override string ToString() => nameof(Password);
}
