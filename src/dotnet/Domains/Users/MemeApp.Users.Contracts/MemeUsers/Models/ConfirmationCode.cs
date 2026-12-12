using MessagePack;

namespace MemeApp.Users.Contracts;

[MessagePackObject(AllowPrivate = true)]
public sealed partial record ConfirmationCode
{
    [Key(0)]
    public string Value { get; }

    [SerializationConstructor]
    private ConfirmationCode(string value)
    {
        Value = value;
    }

    public static ConfirmationCode New(string value) => new(value);

    public bool Validate() => Validate(Value);

    public static bool Validate(string? value) =>
        value is { Length: 4 } && value.All(char.IsAsciiDigit);

    public override string ToString() => nameof(ConfirmationCode);
}
